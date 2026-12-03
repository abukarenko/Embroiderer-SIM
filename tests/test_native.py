"""Compare native peripheral scheduling to the Python reference engine."""
from pathlib import Path
import sys
import unittest
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'engine'))
from machine import FirmwareMachine

@unittest.skipUnless((ROOT/'engine/native/scheduler.dll').exists(),'Native DLL is not built')
class NativeTests(unittest.TestCase):
    def run_design(self,variant,native):
        m=FirmwareMachine(ROOT,variant,native=native)
        try:
            self.assertEqual(m.snapshot()['engine'],'native' if native else 'python')
            m.apply_settings({'40':4,'39':2})
            m.drain_events()
            m.load('M100\nM3S740\n'+'G1X1F2000\nG1X0\n'*3+'M6\nM3S740\nG0X4\n'+'G1X5F2000\nG1X4\n'*3+'M30')
            m.start();events=[];holds=[]
            for _ in range(5000):
                m.advance(5);state=m.snapshot();events.extend(m.drain_events())
                if state['state']==16:
                    holds.append(state['tail']);m.realtime('~')
                if m.finished or m.failed:break
            self.assertTrue(m.finished,state)
            return ({k:state[k] for k in ('x','y','stitches','trims','motor','pwm','settings')},
                    [e for e in events if e['type'] in ('stitch','trim')],holds)
        finally:m.close()

    def test_reference_and_native_have_identical_stitches_trims_pauses_and_settings(self):
        for variant in ('manual','auto'):
            with self.subTest(variant=variant):
                self.assertEqual(self.run_design(variant,False),self.run_design(variant,True))

    def test_firmware_tick_controls_one_second_trim(self):
        m=FirmwareMachine(ROOT)
        try:
            m.command('M8');m.advance(500)
            self.assertEqual(m.snapshot()['pwm'],200)
            m.advance(600)
            self.assertEqual(m.snapshot()['pwm'],500)
            self.assertEqual(m.trim_count,1)
            self.assertAlmostEqual(m.now/1e6,1.1,places=6)
        finally:m.close()

if __name__=='__main__':unittest.main()
