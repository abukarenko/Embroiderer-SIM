"""End-to-end tests: actual Grbl_Run, serial parser, planner, timers and needle."""
from pathlib import Path
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "engine"))
from machine import FirmwareMachine


class MachineTests(unittest.TestCase):
    def make(self, variant="manual"):
        m = FirmwareMachine(ROOT, variant)
        m.drain_events()
        return m

    def until(self, m, predicate, limit=6000):
        for _ in range(int(limit / 5)):
            m.advance(5)
            if predicate(m.snapshot()):
                return m.snapshot()
        self.fail("Virtual-time deadline: " + str(m.snapshot()))

    def test_boot_and_real_settings_queue(self):
        m = self.make()
        self.assertEqual(m.snapshot()["pwm"], 500)
        for command in ["$37=65", "$39=10", "$40=0", "$41=1"]:
            m.command(command)
        m.advance(50)
        settings = m.snapshot()["settings"]
        self.assertEqual((settings["37"], settings["39"], settings["40"], settings["41"]), (65, 10, 0, 1))
        reboot = FirmwareMachine(ROOT, "manual", m.data("EE_Buffer"))
        self.assertEqual(reboot.snapshot()["settings"], settings)

    def test_serial_to_real_steps_and_no_thread_across_jump(self):
        m = self.make()
        m.load((ROOT / "examples/bench.ngc").read_text())
        m.start()
        result = self.until(m, lambda s: s["finished"])
        self.assertEqual((result["x"], result["y"], result["stitches"], result["trims"]), (4, 0, 3, 2))
        self.assertFalse(result["motor"])
        stitches = [e for e in m.drain_events() if e["type"] == "stitch"]
        self.assertEqual((stitches[-1]["x0"], stitches[-1]["y0"]), (3, 0))
        self.assertEqual(stitches[-1]["line"], 7)

    def test_tail_pause_and_resume_are_firmware_owned(self):
        m = self.make()
        m.load("$40=1\nM100\nG1X1F1000\nM30")
        m.start()
        result = self.until(m, lambda s: s["tail"])
        self.assertEqual(result["stitches"], 1)
        self.assertEqual(result["state"], 16)
        self.assertEqual(result["pwm"], 500)
        states = set()
        for _ in range(60):
            m.advance(10)
            states.add(m.snapshot()["lamp"])
        self.assertEqual(states, {False, True})
        m.realtime("~")
        result = self.until(m, lambda s: s["finished"])
        self.assertEqual(result["stitches"], 1)

    def test_faulty_sensor_blocks_steps_and_recovers(self):
        m = self.make()
        m.needle_mode = "up"
        m.load("$40=0\nM100\nG1X1F1000\nM30")
        m.start(); m.advance(250)
        self.assertTrue(m.snapshot()["waiting"])
        self.assertEqual(m.position(), (0, 0))
        m.needle_mode = "auto"
        self.until(m, lambda s: s["finished"])
        self.assertEqual(m.position(), (1, 0))

    def test_pause_finishes_xy_and_does_not_run_next_block(self):
        m = self.make()
        m.load("$40=0\nM100\nG1X2F1000\nG1Y1\nM30")
        m.start()
        self.until(m, lambda s: s["state"] == 8 and s["x"] > 0.2)
        m.realtime("!")
        result = self.until(m, lambda s: s["state"] == 16)
        self.assertEqual((result["x"], result["y"], result["pwm"]), (2, 0, 500))
        m.advance(150)
        self.assertEqual(m.position(), (2, 0))
        m.realtime("~")
        self.until(m, lambda s: s["finished"])
        self.assertEqual(m.position(), (2, 1))

    def test_m6_change_and_monochrome(self):
        for mono in [0, 1]:
            with self.subTest(monochrome=mono):
                m = self.make()
                m.load(f"$40=0\n$41={mono}\nM100\nG1X1F1000\nM6\nG1Y1\nM30")
                m.start()
                if not mono:
                    self.until(m, lambda s: s["state"] == 16)
                    m.realtime("~")
                result = self.until(m, lambda s: s["finished"])
                self.assertEqual(result["trims"], 1 if mono else 2)
                self.assertEqual(m.color, 0 if mono else 1)

    def test_automatic_trim_before_real_rapid(self):
        m = self.make()
        m.load("$40=0\n$39=2\nM100\nG1X1F1000\nG0X4\nM30")
        m.start()
        self.until(m, lambda s: s["finished"])
        trims = [e for e in m.drain_events() if e["type"] == "trim"]
        self.assertEqual(len(trims), 2)
        self.assertEqual(trims[0]["x"], 1)

    def test_one_stitch_step_and_continue(self):
        m = self.make()
        m.load("$40=0\nM100\nG1X1F1000\nG1Y1\nM30")
        m.start(step=True)
        result = self.until(m, lambda s: s["state"] == 16)
        self.assertEqual((result["stitches"], result["x"], result["y"]), (1, 1, 0))
        m.realtime("~")
        self.until(m, lambda s: s["finished"])

    def test_actual_firmware_rejects_bad_gcode_and_stops_sender(self):
        m = self.make()
        m.load("G2X1I1\nG1X20F1000")
        m.start(); self.until(m, lambda s: m.failed)
        self.assertEqual(m.position(), (0, 0))
        self.assertEqual(m.next_line, 1)
        self.assertTrue(any(e.get("text") == "error:20" for e in m.drain_events()))

    def test_auto_variant_executes_and_bounds_speed(self):
        m = self.make("auto")
        m.load("$40=0\nM100\nG1X1F1000\nM30")
        m.start()
        self.until(m, lambda s: s["waiting"])
        self.assertEqual(m.snapshot()["pwm"], 860)
        self.until(m, lambda s: s["finished"])

    def test_physical_button_debounce_and_release_to_resume(self):
        m = self.make()
        m.advance(50)
        m.put32(m.GPIOB + 8, m.get32(m.GPIOB + 8) & ~(1 << 14))
        m.advance(10)
        self.assertEqual(m.snapshot()["state"], 0)
        m.advance(40)
        self.assertEqual(m.snapshot()["state"], 16)
        self.assertTrue(m.snapshot()["lamp"])
        m.put32(m.GPIOB + 8, m.get32(m.GPIOB + 8) | (1 << 14))
        m.advance(50)
        m.put32(m.GPIOB + 8, m.get32(m.GPIOB + 8) & ~(1 << 14))
        m.advance(50)
        self.assertEqual(m.snapshot()["state"], 0)


if __name__ == "__main__":
    unittest.main()
