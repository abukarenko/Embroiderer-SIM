"""JSON-lines process boundary between the desktop app and ARM simulator."""
import argparse
import json
import math
from pathlib import Path
import queue
import sys
import threading
import time
import traceback
from machine import FirmwareMachine


def emit(value):
    print(json.dumps(value, ensure_ascii=False, allow_nan=False), flush=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--variant", choices=["manual", "auto"], default="manual")
    parser.add_argument("--data-dir", type=Path)
    args = parser.parse_args()
    commands = queue.Queue()

    def reader():
        for line in sys.stdin:
            try:
                commands.put(json.loads(line))
            except ValueError as exc:
                commands.put({"op": "invalid", "error": str(exc)})
        commands.put({"op": "quit"})

    threading.Thread(target=reader, daemon=True).start()
    data_dir = args.data_dir or args.root / "data"
    memory_file = data_dir / "eeprom.bin"
    memory = memory_file.read_bytes() if memory_file.exists() else None
    if memory is not None and len(memory) != 1024:
        raise ValueError("Повреждён файл виртуальной EEPROM: ожидается 1024 байта")
    machine = FirmwareMachine(args.root, args.variant, memory)
    saved_memory = memory

    def save_memory():
        nonlocal saved_memory
        current = machine.data("EE_Buffer")
        if current != saved_memory:
            data_dir.mkdir(parents=True, exist_ok=True)
            temporary = memory_file.with_suffix(".tmp")
            temporary.write_bytes(current)
            temporary.replace(memory_file)
            saved_memory = current
    speed = 1.0
    auto_operator = False
    operator_paused = False
    handled_hold = None
    emit({"type": "ready", "version": "0.4.16", "firmware": "0.4.0", "sha256": machine.firmware_hash})
    last, next_state = time.perf_counter(), 0.0
    credit = 0.0
    rate_wall, rate_sim, actual_rate = last, machine.now, 0.0
    while True:
        try:
            while not commands.empty():
                item = commands.get_nowait()
                op = item.get("op")
                if op == "quit":
                    save_memory()
                    machine.close()
                    return
                if op == "load":
                    machine.load(item["text"])
                    handled_hold = None
                    emit({"type": "loaded", "lines": len(machine.lines)})
                elif op == "start":
                    operator_paused = False
                    machine.start()
                elif op == "step":
                    operator_paused = True
                    machine.start(step=True)
                elif op == "pause":
                    operator_paused = True
                    machine.realtime("!")
                elif op == "resume":
                    operator_paused = False
                    machine.realtime("~")
                elif op == "auto_operator":
                    auto_operator = bool(item["enabled"])
                elif op == "command":
                    machine.command(item["text"])
                    if item["text"].strip().startswith("$") and "=" in item["text"]:
                        machine.command("$$")
                elif op == "settings":
                    result = machine.apply_settings(item["changes"])
                    result["request"] = item.get("request")
                    emit(result)
                elif op == "override":
                    machine.realtime(item["command"])
                elif op == "needle":
                    mode = item["mode"]
                    if mode not in ("auto", "up", "down"):
                        raise ValueError("Некорректный режим датчика")
                    machine.needle_mode = mode
                elif op == "speed":
                    value = float(item["value"])
                    if not math.isfinite(value) or value not in (0, .25, .5, 1, 2, 4, 8, 16):
                        raise ValueError("Некорректный масштаб времени")
                    speed = value
                    credit = 0
                    last = time.perf_counter()
                elif op == "rpm":
                    value = float(item["value"])
                    if not math.isfinite(value): raise ValueError("Некорректная скорость модели")
                    machine.max_rpm = max(120, min(6000, value))
                elif op == "button":
                    if item["pressed"]: operator_paused = machine.byte("sys") != 16
                    value = machine.get32(machine.GPIOB + 8)
                    machine.put32(machine.GPIOB + 8, value & ~(1 << 14) if item["pressed"] else value | (1 << 14))
                elif op == "reset":
                    memory = machine.data("EE_Buffer")
                    variant = item.get("variant", machine.variant)
                    old_rpm, old_needle = machine.max_rpm, machine.needle_mode
                    machine.close()
                    machine = FirmwareMachine(args.root, variant, memory)
                    machine.max_rpm, machine.needle_mode = old_rpm, old_needle
                    operator_paused = False
                    handled_hold = None
                    credit = 0
                    rate_wall, rate_sim, actual_rate = time.perf_counter(), machine.now, 0.0
                    emit({"type": "reset", "variant": variant})
                elif op not in ("load", "invalid"):
                    raise ValueError("Неизвестная операция: " + str(op))
                if op == "invalid":
                    raise ValueError(item["error"])
        except (ValueError, KeyError) as exc:
            emit({"type": "error", "text": str(exc)})
        now = time.perf_counter()
        elapsed = max(0, now - last)
        last = now
        # Accumulate requested virtual time instead of dropping it at a 20 ms cap.
        # Bound backlog and wall-time work so control commands remain responsive.
        credit = min(250, credit + elapsed * 1000 * speed) if speed else 20
        work_deadline = now + .015
        while credit >= .5:
            amount = min(5, credit)
            machine.advance(amount)
            credit -= amount
            if time.perf_counter() >= work_deadline: break
        hold = machine.byte("sys") == 16
        tail = bool(machine.byte("embroidery_tail_pause"))
        key = (machine.current_line, machine.color, tail)
        if not hold: handled_hold = None
        if (auto_operator and not operator_paused and machine.running and not machine.failed
                and hold and not machine.byte("embroidery_motor_enabled")
                and (tail or machine.thread_change_pending) and key != handled_hold):
            handled_hold = key
            emit({"type": "serial", "text": "Автооператор: " + ("хвостик обрезан" if tail else "нить заменена") + "; продолжение", "line": machine.current_line})
            machine.realtime("~")
        for event in machine.drain_events():
            emit(event)
        now = time.perf_counter()
        if now - rate_wall >= .5:
            actual_rate = max(0, (machine.now - rate_sim) / 1_000_000 / (now - rate_wall))
            rate_wall, rate_sim = now, machine.now
        if now >= next_state:
            state = machine.snapshot()
            state.update({"requestedSpeed": speed, "actualSpeed": actual_rate})
            emit(state)
            save_memory()
            next_state = now + 0.05
        if speed and credit < .5: time.sleep(.001)



if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        traceback.print_exc(file=sys.stderr)
        emit({"type": "fatal", "text": str(exc)})
        sys.exit(1)
