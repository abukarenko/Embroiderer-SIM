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


if __name__ == "__main__": unittest.main()
