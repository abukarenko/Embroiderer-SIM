"""Execute the unmodified Embroiderer ARM ELF with virtual STM32 peripherals.

GRBL parses the input, plans moves, generates steps and owns all workflow states.
This module supplies time, TIM2/TIM3 interrupts, serial I/O and a sewing motor.
It is deliberately not a cycle-accurate STM32 or a model of analog circuitry.
"""
from collections import deque
from pathlib import Path
import hashlib
import math
import os
import re
import struct

from elftools.elf.elffile import ELFFile
from unicorn import Uc, UC_ARCH_ARM, UC_MODE_THUMB, UC_MODE_MCLASS, UC_HOOK_CODE, UC_HOOK_MEM_WRITE
from unicorn.arm_const import UC_ARM_REG_PC, UC_ARM_REG_SP, UC_ARM_REG_LR, UC_ARM_REG_R0, UC_ARM_REG_R1, UC_ARM_REG_PRIMASK


class FirmwareMachine:
    SENTINEL = 0x0803F000
    TIM2, TIM3 = 0x40000000, 0x40000400
    GPIOB, GPIOC = 0x40010C00, 0x40011000

    def __init__(self, root: Path, variant="manual", eeprom=None, native=True):
        self.native = None
        self.closed = False
        self.cache_deadline = 1_000_000.0
        self.root, self.variant = Path(root), variant
        self.elf_path = self.root / "firmware" / variant / "Embroiderer.elf"
        self.firmware_hash = hashlib.sha256(self.elf_path.read_bytes()).hexdigest()
        self.uc = Uc(UC_ARCH_ARM, UC_MODE_THUMB | UC_MODE_MCLASS)
        for address, size in [(0x00000000, 0x40000), (0x08000000, 0x40000), (0x20000000, 0x10000),
                              (0x40000000, 0x30000), (0xE000E000, 0x2000)]:
            self.uc.mem_map(address, size)
        with self.elf_path.open("rb") as stream:
            elf = ELFFile(stream)
            self.symbols = {s.name: int(s["st_value"]) for s in elf.get_section_by_name(".symtab").iter_symbols()}
            self.sizes = {s.name: int(s["st_size"]) for s in elf.get_section_by_name(".symtab").iter_symbols()}
            for segment in elf.iter_segments():
                if segment["p_type"] == "PT_LOAD":
                    self.uc.mem_write(segment["p_vaddr"], segment.data())
                    if 0x08000000 <= segment["p_vaddr"] < 0x08040000:
                        self.uc.mem_write(segment["p_vaddr"] - 0x08000000, segment.data())
        self.yield_enabled = False
        self.pending_stitch_line = -1
        self.now = 0.0
        self.rx = deque()
        self.manual_queue = deque()
        self.manual_outstanding = False
        self.events = []
        self.reported_settings = {}
        self.manual_active = None
        self.manual_result = None
        self.serial_partial = ""
        self.lines = []
        self.next_line = 0
        self.current_line = -1
        self.ack_line = -1
        self.outstanding = False
        self.running = False
        self.finished = False
        self.failed = False
        self.needle_mode = "auto"
        self.needle_down = False
        self.needle_phase = 0.0
        self.needle_cycles = 0
        self.stitches = 0
        self.color = 0
        self.trim_count = 0
        self.trim_on = False
        self.max_rpm = 1000.0
        self.step_once = False
        self.pause_after_step = False
        self.thread_change_pending = False
        self.timer_due = {self.TIM2: None, self.TIM3: None}
        self.last_point = (0.0, 0.0)
        self.uc.mem_write(0x0803F800, (eeprom or b"\xff" * 1024)[:1024])
        self.put32(self.GPIOB + 8, (1 << 12) | (1 << 13) | (1 << 14) | (1 << 15))
        self.put32(self.symbols["SystemCoreClock"], 72000000)
        # Filter unrelated peripheral writes in Unicorn, not in Python on every ISR.
        self.mmio_hooks = []
        for address in (0x40010810, self.GPIOB + 0x10, self.GPIOC + 0x10, self.TIM2, self.TIM3):
            self.mmio_hooks.append(self.uc.hook_add(UC_HOOK_MEM_WRITE, self._mmio, begin=address, end=address))
        self._install_hooks()
        self.uc.reg_write(UC_ARM_REG_SP, 0x2000D800)
        self.uc.reg_write(UC_ARM_REG_LR, self.SENTINEL | 1)
        self.uc.reg_write(UC_ARM_REG_PC, self.symbols["Grbl_Run"] | 1)
        # Grbl_Run is the actual application entry point (the hardware LCD/USB
        # initialization preceding it is outside this virtual machine).
        for _ in range(16):
            self._cpu(4000)
        self.rx.extend(b"$X\n$$\n")
        for _ in range(32):
            self._cpu(4000)
        self._update_inputs()
        self.yield_enabled = True
        if native and os.name == "nt" and os.environ.get("EMBROIDERER_ENGINE") != "python" and (Path(__file__).parent / "native/scheduler.dll").exists():
            from native_scheduler import NativeScheduler
            scheduler = NativeScheduler(self)
            for hook in self.mmio_hooks: self.uc.hook_del(hook)
            self.mmio_hooks.clear()
            for name in ('HAL_GetTick','HAL_Delay','BoardTest_Task','BoardTest_SetGrblStatus','grbl_serial_flush'):
                if name in self.code_hooks: self.uc.hook_del(self.code_hooks.pop(name))
            self.native = scheduler

    @property
    def now(self):
        return self.native.state.now if self.native else self._now

    @now.setter
    def now(self, value):
        self._now = value

    def close(self):
        if self.native:
            self._now = self.native.state.now
            self.native.close()
            self.native = None
        self.closed = True


    def get32(self, address):
        return struct.unpack("<I", self.uc.mem_read(address, 4))[0]

    def put32(self, address, value):
        self.uc.mem_write(address, struct.pack("<I", int(value) & 0xFFFFFFFF))

    def byte(self, name):
        return self.uc.mem_read(self.symbols[name], 1)[0]

    def data(self, name):
        return bytes(self.uc.mem_read(self.symbols[name], self.sizes[name]))

    def _ret(self, value=0):
        self.uc.reg_write(UC_ARM_REG_R0, value)
        self.uc.reg_write(UC_ARM_REG_PC, self.uc.reg_read(UC_ARM_REG_LR))

    def _install_hooks(self):
        callbacks = {
            "HAL_GetTick": lambda: self._ret(int(self.now / 1000) & 0xFFFFFFFF),
            "HAL_Delay": lambda: self._ret(),
            "BoardTest_Task": self._board_task,
            "BoardTest_SetGrblStatus": lambda: self._ret(),
            "grbl_serial_flush": lambda: self._ret(),
            "serial_write": self._serial_write,
            "serial_read": self._serial_read,
            "eeprom_flush": self._flash,
            "embroidery_stitch_complete": self._block_complete,
            "embroidery_wait_stitch": self._wait_stitch,
        }
        self.code_hooks = {}
        for name, callback in callbacks.items():
            if name not in self.symbols:
                continue
            address = self.symbols[name] & ~1
            self.code_hooks[name] = self.uc.hook_add(UC_HOOK_CODE, lambda uc, a, size, data, cb=callback: cb(), begin=address, end=address)

    def _serial_read(self):
        self._feed()
        self._ret(self.rx.popleft() if self.rx else 0xFF)

    def _serial_write(self):
        char = chr(self.uc.reg_read(UC_ARM_REG_R0) & 255)
        if char == "\n":
            text = self.serial_partial.strip()
            self.serial_partial = ""
            match = re.fullmatch(r"\$(\d+)=([-+0-9.eE]+)", text)
            if match:
                self.reported_settings[match[1]] = float(match[2])
            if text:
                self.events.append({"type": "serial", "text": text, "line": self.current_line})
            if text == "ok" or text.startswith("error:"):
                if self.manual_outstanding:
                    self.manual_result = (self.manual_active, text)
                    self.manual_outstanding = False
                elif self.outstanding:
                    self.ack_line = self.current_line
                    self.outstanding = False
                    if text.startswith("error:"):
                        self.failed = True
                        self.running = False
            if "Change thread" in text:
                self.color += 1
                self.thread_change_pending = True
        elif char != "\r":
            self.serial_partial += char
        self._ret()

    def _flash(self):
        self.uc.mem_write(0x0803F800, self.data("EE_Buffer"))
        self._ret()

    def _board_task(self):
        self._ret()
        if self.yield_enabled:
            self.uc.emu_stop()

    def _wait_stitch(self):
        if not self.byte("embroidery_between_stitches"):
            self.last_point = self.position()

    def _block_complete(self):
        self.pending_stitch_line = self.current_line
        # Observe only: the ARM function still executes, including tail pauses.
        if self.step_once:
            self.step_once = False
            self.pause_after_step = True

    def _feed(self):
        if self.pause_after_step:
            self.realtime("!")
            self.pause_after_step = False
        if self.manual_outstanding or self.rx:
            return
        if self.manual_queue:
            self.manual_outstanding = True
            self.manual_active = self.manual_queue.popleft()
            self.rx.extend(self.manual_active.encode("ascii") + b"\n")
            return
        if not self.running or self.outstanding or self.failed:
            return
        if self.next_line >= len(self.lines):
            state = self.byte("sys")
            if state == 0 and not self.byte("embroidery_between_stitches") and not self.byte("embroidery_waiting"):
                self.running = False
                self.finished = True
            return
        index, line = self.lines[self.next_line]
        self.next_line += 1
        self.current_line = index
        self.outstanding = True
        self.rx.extend(line.encode("ascii", errors="replace") + b"\n")
        self.events.append({"type": "command", "line": index, "text": line})

    def _mmio(self, uc, access, address, size, value, user):
        for port in [0x40010800, self.GPIOB, self.GPIOC]:
            if address == port + 0x10:
                old = self.get32(port + 12)
                self.put32(port + 12, (old | (value & 0xFFFF)) & ~(value >> 16))
        for timer in (self.TIM2, self.TIM3):
            if address == timer:
                if not value & 1:
                    self.timer_due[timer] = None
                elif self.timer_due[timer] is None:
                    self.timer_due[timer] = self.now + self._period(timer)

    def _period(self, timer):
        return max(0.05, (self.get32(timer + 0x28) + 1) * (self.get32(timer + 0x2C) + 1) / 72.0)

    def _cpu(self, count=2500):
        self.uc.emu_start(self.uc.reg_read(UC_ARM_REG_PC) | 1, self.SENTINEL, count=count)

    def _interrupt(self, timer):
        if not self.get32(timer) & 1:
            self.timer_due[timer] = None
            return
        context = self.uc.context_save()
        if timer == self.TIM3:
            self.put32(timer, self.get32(timer) & ~1)  # OPM clears CEN on update.
            self.timer_due[timer] = None
        else:
            self.timer_due[timer] = self.now + self._period(timer)
        self.put32(timer + 0x10, self.get32(timer + 0x10) | 1)
        self.uc.reg_write(UC_ARM_REG_SP, 0x2000F000)
        self.uc.reg_write(UC_ARM_REG_LR, self.SENTINEL | 1)
        name = "TIM2_IRQHandler" if timer == self.TIM2 else "TIM3_IRQHandler"
        self.uc.emu_start(self.symbols[name] | 1, self.SENTINEL, count=50000)
        if self.uc.reg_read(UC_ARM_REG_PC) != self.SENTINEL:
            raise RuntimeError("Virtual timer interrupt exceeded its instruction budget")
        self.uc.context_restore(context)

    def _update_inputs(self):
        inverted = self.byte("probe_invert_mask")
        raw = int(self.needle_down) ^ inverted
        value = self.get32(self.GPIOB + 8)
        value = (value & ~(1 << 15)) | ((1 << 15) if raw else 0)
        self.put32(self.GPIOB + 8, value)

    def _mechanics(self, microseconds):
        settings = self.data("settings")
        neutral = struct.unpack_from("<H", settings, 112)[0]
        maximum = struct.unpack_from("<H", settings, 116)[0]
        trim = struct.unpack_from("<H", settings, 110)[0]
        pwm = self.get32(0x40012C34)
        cutting = pwm < neutral and pwm <= trim
        if cutting and not self.trim_on:
            self.trim_count += 1
            self.events.append({"type": "trim", "x": self.position()[0], "y": self.position()[1]})
        self.trim_on = cutting
        if self.needle_mode != "auto":
            self.needle_down = self.needle_mode == "down"
        elif pwm > neutral and self.byte("embroidery_motor_enabled"):
            rpm = 120 + (self.max_rpm - 120) * min(1, (pwm - neutral) / max(1, maximum - neutral))
            before = self.needle_down
            self.needle_phase = (self.needle_phase + microseconds * rpm / 60_000_000) % 1
            self.needle_down = 0.46 <= self.needle_phase < 0.84
            if before and not self.needle_down:
                self.needle_cycles += 1
                if self.byte("embroidery_between_stitches"):
                    x, y = self.position()
                    self.stitches += 1
                    self.events.append({"type": "stitch", "x": x, "y": y, "x0": self.last_point[0],
                                        "y0": self.last_point[1], "color": self.color, "line": self.pending_stitch_line})
                    self.last_point = (x, y)
        # A neutral pedal stops a servo in its upper position in this machine
        # model. The real drive's positioning mechanics are not emulated.
        else:
            self.needle_phase = 0
            self.needle_down = False
        self._update_inputs()

    def advance(self, milliseconds):
        if self.closed: raise RuntimeError("Симулятор закрыт")
        # Clear translated host code only between emulation calls. Repeated IRQ
        # context switches otherwise grow Unicorn's translation cache until its
        # Windows JIT writer faults. CPU/RAM/timers and virtual time are retained.
        remaining = milliseconds
        while remaining > 0:
            amount = min(remaining, max(0.001, (self.cache_deadline - self.now) / 1000))
            self._advance_slice(amount)
            remaining -= amount
            if self.now >= self.cache_deadline:
                self.uc.ctl_flush_tb()
                self.cache_deadline = self.now + 1_000_000.0

    def _advance_slice(self, milliseconds):
        if self.native:
            self.native.advance(self, milliseconds)
            return
        target = self.now + milliseconds * 1000
        while self.now < target:
            self._cpu()
            # Do not preempt a firmware critical section.
            for _ in range(100):
                if not self.uc.reg_read(UC_ARM_REG_PRIMASK):
                    break
                self._cpu(100)
            end = min(target, self.now + 500)
            while True:
                candidates = [(due, timer) for timer, due in self.timer_due.items() if due is not None and due <= end]
                if not candidates:
                    break
                due, timer = min(candidates)
                self._mechanics(max(0, due - self.now))
                self.now = max(self.now, due)
                self._interrupt(timer)
            self._mechanics(max(0, end - self.now))
            self.now = end
            self._feed()

    def position(self):
        steps = struct.unpack("<4i", self.data("sys_position"))
        scale = struct.unpack_from("<4f", self.data("settings"))
        return tuple(steps[i] / max(0.001, scale[i]) for i in (0, 1))

    def realtime(self, text):
        if text == "~": self.thread_change_pending = False
        codes = {"!": 0x21, "~": 0x7e, "?": 0x3f,
                 "feed_reset": 0x90, "feed_plus10": 0x91, "feed_minus10": 0x92,
                 "feed_plus1": 0x93, "feed_minus1": 0x94,
                 "spindle_reset": 0x99, "spindle_plus10": 0x9a, "spindle_minus10": 0x9b,
                 "spindle_plus1": 0x9c, "spindle_minus1": 0x9d}
        if text not in codes:
            raise ValueError("Unsupported realtime command")
        # Inject an actual USB receive byte; the firmware owns override flags and limits.
        context = self.uc.context_save()
        try:
            self.uc.mem_write(0x2000FF00, bytes([codes[text]]))
            self.uc.reg_write(UC_ARM_REG_R0, 0x2000FF00)
            self.uc.reg_write(UC_ARM_REG_R1, 1)
            self.uc.reg_write(UC_ARM_REG_SP, 0x2000F000)
            self.uc.reg_write(UC_ARM_REG_LR, self.SENTINEL | 1)
            self.uc.emu_start(self.symbols["grbl_serial_receive"] | 1, self.SENTINEL, count=50000)
            if self.uc.reg_read(UC_ARM_REG_PC) != self.SENTINEL:
                raise RuntimeError("Realtime receive exceeded instruction budget")
        finally:
            self.uc.context_restore(context)

    def apply_settings(self, changes):
        if self.running or self.outstanding or self.byte("sys") != 0 or self.byte("embroidery_motor_enabled") or self.byte("embroidery_waiting"):
            raise ValueError("Настройки GRBL записываются после завершения файла или сброса, при остановленном приводе")
        if not isinstance(changes, dict) or not changes:
            raise ValueError("Нет изменённых настроек")
        commands = []
        for key, value in changes.items():
            if str(key) not in self.reported_settings or not isinstance(value, (int, float)) or not math.isfinite(value) or value < 0:
                raise ValueError("Некорректная настройка $" + str(key))
            if int(key) >= 100 and value <= 0:
                raise ValueError("Параметры осей должны быть больше нуля")
            commands.append((str(key), "$" + str(key) + "=" + format(value, ".9g")))
        def execute(line):
            self.manual_result = None
            self.command(line)
            for _ in range(200):
                self.advance(2)
                if self.manual_result is not None and self.manual_result[0] == line:
                    return self.manual_result[1]
            raise ValueError("Нет подтверждения прошивки для " + line)
        # Finish any already accepted terminal command before the batch.
        for _ in range(200):
            if not self.manual_outstanding and not self.manual_queue and not self.rx: break
            self.advance(2)
        else: raise ValueError("Дождитесь ответа на предыдущую команду")
        if self.byte("sys") != 0 or self.byte("embroidery_motor_enabled") or self.byte("embroidery_waiting"):
            raise ValueError("Остановите привод перед записью настроек")
        applied = []; error = None
        for key, line in commands:
            answer = execute(line)
            if answer != "ok":
                error = line + ": " + answer
                break
            applied.append(key)
        execute("$$")
        return {"type": "settings_result", "ok": error is None, "applied": applied, "error": error}

    def command(self, line):
        if self.running or self.outstanding:
            raise ValueError("Дождитесь окончания файла или выполните сброс перед ручной командой")
        line.encode("ascii")
        self.manual_queue.append(line)
        self._feed()

    def load(self, text):
        if self.running or self.outstanding:
            raise ValueError("Сначала остановите выполнение файла сбросом")
        self.lines = [(i, line) for i, line in enumerate(text.splitlines()) if line.strip()]
        self.next_line = 0
        self.current_line = self.ack_line = -1
        self.finished = self.failed = False

    def start(self, step=False):
        if self.failed:
            raise ValueError("Исправьте ошибку G-code и загрузите файл заново")
        self.running = True
        self.step_once = step
        self.realtime("~")
        self._feed()

    def snapshot(self):
        x, y = self.position()
        state = self.byte("sys")
        states = {0: "Готов", 1: "Авария", 2: "Проверка", 4: "Поиск нуля", 8: "Движение", 16: "Пауза", 32: "Jog", 64: "Дверь", 128: "Сон"}
        waiting = bool(self.byte("embroidery_waiting"))
        tail = bool(self.byte("embroidery_tail_pause"))
        status = "Обрежьте хвостик" if tail else ("Ожидание иглы" if waiting and state == 0 else states.get(state, str(state)))
        if self.running and self.next_line >= len(self.lines) and not self.outstanding and self.byte("embroidery_motor_enabled"):
            status = "Файл передан · привод работает"
        if self.finished:
            status = "Завершено"
        if self.failed:
            status = "Ошибка G-code"
        settings = self.data("settings")
        profile = {str(i + 33): struct.unpack_from("<H", settings, 110 + i * 2)[0] / 10 for i in range(5)}
        profile.update({"38": settings[120], "39": struct.unpack_from("<f", settings, 124)[0], "40": settings[121], "41": settings[128]})
        return {"type": "state", "status": status, "state": state, "tail": tail, "waiting": waiting,
                "x": x, "y": y, "pwm": self.get32(0x40012C34), "motor": bool(self.byte("embroidery_motor_enabled")),
                "needleDown": self.needle_down, "phase": self.needle_phase, "needleMode": self.needle_mode,
                "cycles": self.needle_cycles, "stitches": self.stitches, "thread": self.color, "trims": self.trim_count,
                "lamp": bool(self.get32(self.GPIOC + 12) & 64), "line": self.current_line, "ack": self.ack_line,
                "total": len(self.lines), "sent": self.next_line, "running": self.running, "finished": self.finished,
                "simSeconds": self.now / 1_000_000, "variant": self.variant, "settings": {**self.reported_settings, **profile},
                "overrides": {"feed": self.data("sys")[7], "rapid": self.data("sys")[8], "spindle": self.data("sys")[9]},
                "maxRpm": self.max_rpm, "engine": "native" if self.native else "python"}

    def drain_events(self):
        events, self.events = self.events, []
        return events
