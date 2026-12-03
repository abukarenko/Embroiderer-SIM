"""Long embroidery regression: complete the star beyond the former 512-stitch crash."""
from pathlib import Path
import ctypes as C
import json
import os
import re
import sys
import time
import unittest
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'engine'))
from machine import FirmwareMachine

class Memory(C.Structure):
    _fields_=[('cb',C.c_ulong),('faults',C.c_ulong)]+[(name,C.c_size_t) for name in
        ('peak','working','peak_pool','pool','peak_nonpaged','nonpaged','pagefile','peak_pagefile')]

def working_set():
    counters=Memory();counters.cb=C.sizeof(counters)
    kernel=C.WinDLL('kernel32');kernel.GetCurrentProcess.restype=C.c_void_p
    psapi=C.WinDLL('psapi');psapi.GetProcessMemoryInfo.argtypes=[C.c_void_p,C.POINTER(Memory),C.c_ulong]
    if not psapi.GetProcessMemoryInfo(kernel.GetCurrentProcess(),C.byref(counters),counters.cb):raise C.WinError()
    return counters.working

@unittest.skipUnless(os.name=='nt','Windows JIT regression')
class LongRunTests(unittest.TestCase):
    def test_full_star_finishes_with_bounded_memory(self):
        source=Path(os.environ.get('EMBROIDERER_LONG_DESIGN',str(ROOT/'examples/tatami-star.ngc')))
        m=FirmwareMachine(ROOT);start=time.perf_counter();peak=working_set();holds=0;next_sample=100
        try:
            m.load(source.read_text(encoding='utf-8-sig'));m.start()
            for i in range(300000):
                m.advance(5);m.drain_events()
                if i%200==0:peak=max(peak,working_set())
                if m.stitches>=next_sample:
                    print(f'{m.stitches} stitches / {m.now/1e6:.1f} firmware seconds / {peak/1048576:.1f} MiB',flush=True)
                    next_sample+=100
                if m.byte('sys')==16:
                    holds+=1;m.realtime('~')
                if m.finished or m.failed:break
            result={'finished':m.finished,'stitches':m.stitches,'holds':holds,'firmwareSeconds':m.now/1e6,
                    'wallSeconds':time.perf_counter()-start,'peakWorkingMiB':peak/1048576,'design':source.name,
                    'x':m.position()[0],'y':m.position()[1],'pwm':m.snapshot()['pwm']}
            print(json.dumps(result),flush=True)
            (ROOT/'artifacts').mkdir(exist_ok=True)
            (ROOT/'artifacts/long-run-033.json').write_text(json.dumps(result,indent=2),encoding='utf8')
            self.assertTrue(m.finished,result);self.assertFalse(m.failed)
            # A 0.001 mm connector rounds to the same 400 step/mm XY point.
            # The firmware correctly emits no needle cycle for that zero-step move.
            previous=(0,0);expected=0
            for line in source.read_text(encoding='utf-8-sig').splitlines():
                if not re.match(r'G[01]X',line):continue
                xy=dict(re.findall(r'([XY])([-+\d.]+)',line))
                point=tuple(round(float(xy.get(key,previous[j]/400))*400) for j,key in enumerate('XY'))
                expected+=int(line.startswith('G1') and point!=previous)
                previous=point
            self.assertGreater(expected,1400)
            self.assertEqual(m.stitches,expected);self.assertEqual(holds,1)
            self.assertLess(peak,128*1048576,'Translation cache memory must remain bounded')
            self.assertFalse(m.snapshot()['motor'])
        finally:m.close()

if __name__=='__main__':unittest.main()
