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


    def test_independent_regions_and_thread_changes_on_both_firmwares(self):
        with tempfile.TemporaryDirectory() as temporary:
            output=Path(temporary)/'colors.ngc'
            subprocess.run(['dotnet','run','--project',str(ROOT/'tests/EmbroidererSim.Tests'),'-c','Release','--',
                            '--test-regions',str(ROOT),str(output)],check=True,capture_output=True,text=True,encoding='utf8',timeout=60)
            for program in ('regions-mini.ngc','nested-mini.ngc'):
                code=(Path(temporary)/program).read_text(encoding='utf8')
                expected=sum(line.startswith('G1X') for line in code.splitlines())
                changes=sum(line=='M6' for line in code.splitlines())
                self.assertEqual(changes,2)  # Two fill spools, then one shared outline spool.
                for variant in ('manual','auto'):
                    with self.subTest(variant=variant, program=program):
                        m=FirmwareMachine(ROOT,variant)
                        try:
                            m.drain_events();m.load(code);m.start();events=[];thread_holds=0
                            for _ in range(15000):
                                m.advance(5);events.extend(m.drain_events())
                                state=m.snapshot()
                                if state['state']==16:
                                    if not state['tail']:thread_holds+=1
                                    m.realtime('~')
                                if m.finished or m.failed:break
                            self.assertTrue(m.finished,state);self.assertFalse(m.failed)
                            self.assertEqual(m.stitches,expected)
                            self.assertEqual(thread_holds,changes)
                            self.assertEqual(state['thread'],changes)
                            self.assertEqual(set(e['color'] for e in events if e['type']=='stitch'),set(range(changes+1)))
                            self.assertFalse(state['motor']);self.assertEqual(state['pwm'],500)
                        finally:m.close()


if __name__ == "__main__": unittest.main()
