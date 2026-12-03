"""GRBL settings readback, acknowledgements and realtime speed controls."""
from pathlib import Path
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'engine'))
from machine import FirmwareMachine
from tests.test_worker import Worker


class GrblTests(unittest.TestCase):
    def test_full_settings_batch_readback_and_reboot(self):
        machine = FirmwareMachine(ROOT)
        self.assertEqual(len(machine.snapshot()['settings']), 49)
        self.assertEqual(machine.snapshot()['settings']['110'], 600)
        result = machine.apply_settings({'110': 2400, '111': 2500, '120': 100, '121': 110, '40': 0})
        self.assertTrue(result['ok'])
        self.assertEqual(result['applied'], ['110', '111', '120', '121', '40'])
        reboot = FirmwareMachine(ROOT, eeprom=machine.data('EE_Buffer'))
        for key, value in {'110': 2400, '111': 2500, '120': 100, '121': 110, '40': 0}.items():
            self.assertEqual(reboot.snapshot()['settings'][key], value)

    def test_firmware_error_stops_batch_and_reads_actual_values(self):
        machine = FirmwareMachine(ROOT)
        result = machine.apply_settings({'110': 2500, '34': 90, '111': 2700})
        self.assertFalse(result['ok'])
        self.assertEqual(result['applied'], ['110'])
        self.assertIn('error:', result['error'])
        values = machine.snapshot()['settings']
        self.assertEqual((values['110'], values['34'], values['111']), (2500, 50, 600))
        self.assertTrue(machine.apply_settings({'111': 2700})['ok'])

    def test_invalid_values_do_not_change_memory(self):
        machine = FirmwareMachine(ROOT)
        before = machine.data('EE_Buffer')
        for changes in ({'999': 1}, {'110': 0}, {'120': float('nan')}, {'111': float('inf')}):
            with self.assertRaises(ValueError): machine.apply_settings(changes)
        self.assertEqual(before, machine.data('EE_Buffer'))

    def test_realtime_overrides_during_file_on_both_variants(self):
        for variant in ('manual', 'auto'):
            with self.subTest(variant=variant):
                machine = FirmwareMachine(ROOT, variant)
                machine.apply_settings({'40': 0})
                machine.load('M100\nM3S650\n' + 'G1X1F1000\nG1X0\n'*30 + 'M30')
                machine.start(); machine.advance(100)
                before = machine.snapshot()['pwm']
                machine.realtime('spindle_minus10'); machine.realtime('feed_plus10')
                machine.advance(400)
                state = machine.snapshot()
                self.assertEqual(state['overrides'], {'feed': 110, 'rapid': 100, 'spindle': 90})
                self.assertLess(state['pwm'], before)
                self.assertTrue(state['running'])
                with self.assertRaises(ValueError): machine.apply_settings({'110': 2400})
                machine.realtime('spindle_reset'); machine.realtime('feed_reset'); machine.advance(400)
                self.assertEqual(machine.snapshot()['overrides']['spindle'], 100)
                self.assertEqual(machine.snapshot()['overrides']['feed'], 100)
                self.assertFalse(machine.failed)

    def test_worker_time_speed_rpm_and_override_while_running(self):
        with tempfile.TemporaryDirectory() as data:
            worker = Worker(data)
            try:
                worker.until(lambda m: m['type']=='ready')
                worker.send(op='settings', changes={'40':0,'110':2400}, request='test')
                result = worker.until(lambda m:m['type']=='settings_result')
                self.assertTrue(result['ok']); self.assertEqual(result['request'],'test')
                worker.send(op='load', text='M100\nM3S650\n'+'G1X1F1000\nG1X0\n'*100+'M30')
                worker.send(op='start')
                worker.until(lambda m:m['type']=='state' and m['running'])
                worker.send(op='speed',value=0)
                worker.send(op='rpm',value=1800)
                worker.send(op='override',command='feed_plus10')
                fast = worker.until(lambda m:m['type']=='state' and m.get('requestedSpeed')==0 and m.get('overrides',{}).get('feed')==110)
                self.assertEqual(fast['maxRpm'],1800)
                worker.send(op='speed',value=4)
                worker.until(lambda m:m['type']=='state' and m.get('requestedSpeed')==4)
                worker.send(op='reset')
                state = worker.until(lambda m:m['type']=='state' and not m['running'])
                self.assertEqual(state['maxRpm'],1800)
                self.assertEqual(state['settings']['110'],2400)
                self.assertEqual(state['requestedSpeed'],4)
                self.assertGreaterEqual(state['actualSpeed'],0)
            finally: worker.close()


if __name__ == '__main__': unittest.main()
