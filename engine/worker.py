"""JSON-lines process boundary between the desktop app and ARM simulator."""
import argparse
import json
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
    emit({"type": "ready", "version": "0.3.0", "firmware": "0.4.0", "sha256": machine.firmware_hash})
    last, next_state = time.perf_counter(), 0.0
    while True:
        try:
            while not commands.empty():
                item = commands.get_nowait()
                op = item.get("op")
                if op == "quit":
                    save_memory()
                    return
                if op == "load":
                    machine.load(item["text"])
                    emit({"type": "loaded", "lines": len(machine.lines)})
                elif op == "start":
                    machine.start()
                elif op == "step":
                    machine.start(step=True)
                elif op == "pause":
                    machine.realtime("!")
                elif op == "resume":
                    machine.realtime("~")
                elif op == "command":
                    machine.command(item["text"])
                elif op == "needle":
                    mode = item["mode"]
                    if mode not in ("auto", "up", "down"):
                        raise ValueError("Некорректный режим датчика")
                    machine.needle_mode = mode
                elif op == "speed":
                    speed = max(0.1, min(16, float(item["value"])))
                elif op == "rpm":
                    machine.max_rpm = max(120, min(3000, float(item["value"])))
                elif op == "button":
                    value = machine.get32(machine.GPIOB + 8)
                    machine.put32(machine.GPIOB + 8, value & ~(1 << 14) if item["pressed"] else value | (1 << 14))
                elif op == "reset":
                    memory = machine.data("EE_Buffer")
                    variant = item.get("variant", machine.variant)
                    machine = FirmwareMachine(args.root, variant, memory)
                    emit({"type": "reset", "variant": variant})
                elif op not in ("load", "invalid"):
                    raise ValueError("Неизвестная операция: " + str(op))
                if op == "invalid":
                    raise ValueError(item["error"])
        except (ValueError, KeyError) as exc:
            emit({"type": "error", "text": str(exc)})
        now = time.perf_counter()
        elapsed = min(0.03, now - last)
        last = now
        machine.advance(max(0.5, min(20, elapsed * 1000 * speed)))
        for event in machine.drain_events():
            emit(event)
        if now >= next_state:
            emit(machine.snapshot())
            save_memory()
            next_state = now + 0.05
        time.sleep(0.001)


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        traceback.print_exc(file=sys.stderr)
        emit({"type": "fatal", "text": str(exc)})
        sys.exit(1)
