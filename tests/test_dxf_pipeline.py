"""DXF -> desktop generator -> genuine ARM firmware, for both variants."""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "engine"))
from machine import FirmwareMachine


class PipelineTests(unittest.TestCase):
    def test_generated_program_on_both_firmwares(self):
        with tempfile.TemporaryDirectory() as temporary:
            output = Path(temporary) / "converted.ngc"
            subprocess.run(["dotnet", "run", "--project", str(ROOT / "tests/EmbroidererSim.Tests"), "-c", "Release", "--",
                            "--generate-dxf", str(ROOT), str(ROOT / "examples/dxf-mini.dxf"), str(output)],
                           check=True, capture_output=True, text=True, encoding="utf-8", timeout=60)
            for variant in ("manual", "auto"):
                with self.subTest(variant=variant):
                    machine = FirmwareMachine(ROOT, variant)
                    machine.drain_events(); machine.load(output.read_text()); machine.start()
                    pauses = 0; events = []
                    for _ in range(1200):
                        machine.advance(5); state = machine.snapshot(); events.extend(machine.drain_events())
                        if state["state"] == 16:
                            self.assertTrue(state["tail"])
                            pauses += 1; machine.realtime("~")
                        if machine.finished or machine.failed: break
                    self.assertTrue(machine.finished, machine.snapshot())
                    self.assertFalse(machine.failed)
                    self.assertEqual(machine.stitches, 4)
                    self.assertEqual(machine.position(), (0, 0))
                    self.assertEqual((machine.trim_count, pauses), (1, 1))
                    self.assertFalse(machine.snapshot()["motor"])
                    self.assertFalse(any(event.get("text", "").startswith("error:") for event in events))

    def test_tatami_program_on_both_firmwares(self):
        import re
        with tempfile.TemporaryDirectory() as temporary:
            output = Path(temporary) / "tatami.ngc"
            subprocess.run(["dotnet", "run", "--project", str(ROOT / "tests/EmbroidererSim.Tests"), "-c", "Release", "--",
                            "--generate-fill", str(ROOT), str(output)],
                           check=True, capture_output=True, text=True, encoding="utf-8", timeout=90)
            code = output.read_text()
            commands = [line for line in code.splitlines() if line.startswith("G1X")]
            last_x, last_y = map(float, re.match(r"G1X([-0-9.]+)Y([-0-9.]+)", commands[-1]).groups())
            self.assertGreater(len(commands), 4)
            self.assertNotIn("M8", code)
            for variant in ("manual", "auto"):
                with self.subTest(variant=variant):
                    machine = FirmwareMachine(ROOT, variant)
                    machine.drain_events(); machine.load(code); machine.start()
                    pauses = 0; events = []
                    for _ in range(2400):
                        machine.advance(5); state = machine.snapshot(); events.extend(machine.drain_events())
                        if state["state"] == 16:
                            self.assertTrue(state["tail"])
                            pauses += 1; machine.realtime("~")
                        if machine.finished or machine.failed: break
                    self.assertTrue(machine.finished, machine.snapshot())
                    self.assertFalse(machine.failed)
                    self.assertEqual(machine.stitches, len(commands))
                    x, y = machine.position()
                    self.assertAlmostEqual(x, last_x, delta=.02)
                    self.assertAlmostEqual(y, last_y, delta=.02)
                    self.assertEqual((machine.trim_count, pauses), (1, 1))
                    self.assertFalse(machine.snapshot()["motor"])
                    self.assertFalse(any(event.get("text", "").startswith("error:") for event in events))


if __name__ == "__main__": unittest.main()
