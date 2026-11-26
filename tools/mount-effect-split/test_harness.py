import importlib.util
import json
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent

def module(name):
    spec = importlib.util.spec_from_file_location(name,HERE/(name+'.py'))
    result = importlib.util.module_from_spec(spec); spec.loader.exec_module(result)
    return result

prepare = module('prepare'); analyze = module('analyze'); alloc = module('analyze_alloc')

class SweepTests(unittest.TestCase):
    def setUp(self):
        self.mount = dict(item=0x3ED2,body=1526,offset=9)
        self.lines,self.poses = prepare.scene([self.mount],'gpu',True)

    def test_all_facings_positions_and_relative_front(self):
        self.assertEqual(len(self.poses),48)
        for facing in range(8):
            poses = {p['position']:p for p in self.poses if p['facing']==facing}
            self.assertEqual(set(poses), {'off','own','front','behind','left','right'})
            dx,dy = prepare.VECTORS[facing]
            self.assertEqual((poses['front']['effect_x'],poses['front']['effect_y']),
                             (prepare.X+dx,prepare.Y+dy))

    def test_preflight_before_spawn_and_tagged_props(self):
        text = '\n'.join(self.lines)
        spawn = text.index('say [add horse')
        for marker in ('say [setsaves false','say [self res','say [self set cantwalk false',
                       'say [BenchFx stop','say [BenchFx champ clear',
                       'say [global delete where horse','say [global delete where Item'):
            self.assertLess(text.index(marker),spawn)
        self.assertIn('cantwalk true',text)
        for name in ('floor','step','wall','gold'):
            self.assertIn(prepare.TAG+name,text)
        self.assertEqual(text.count('POSE_BEGIN'),48)
        self.assertEqual(text.count('POSE_END'),48)

    def log(self, split=0, checked=1, tile=True):
        lines = []
        for p in self.poses:
            lines += [f"[ECS] driver> log POSE_BEGIN {p['id']}",
                      '[ECS] mount item 0x3ED2 body 1526']
            if p['position'] != 'off':
                lines += [f"[order-check] renderer=Gpu switch=True mount=0x3ED2 body=1526 facing={p['facing']} graphic=0x37CC effect_x={p['effect_x']+(not tile)} effect_y={p['effect_y']} checked={checked} adjusted=1 conflict=0 clamp_blocked=0 split={split} crossings=0 parity=0"]
            lines += [f"[ECS] driver> log POSE_END {p['id']}"]
        lines += ['[ECS] driver> log MOUNT_SWEEP_CLEANUP_DONE']
        return '\n'.join(lines)

    def test_valid_evidence_passes(self):
        rows,errors = analyze.analyze({'poses':self.poses},self.log())
        self.assertFalse(errors)
        self.assertEqual(sum(r['checked'] for r in rows),40)

    def test_switch_on_split_fails(self):
        self.assertTrue(analyze.analyze({'poses':self.poses},self.log(split=1))[1])

    def test_zero_checks_and_wrong_tile_fail(self):
        for log in (self.log(checked=0),self.log(tile=False),''):
            self.assertTrue(analyze.analyze({'poses':self.poses},log)[1])

    def test_wrong_actual_mount_fails(self):
        log = self.log().replace('mount item 0x3ED2 body 1526','mount item 0x3EA2 body 204')
        self.assertTrue(analyze.analyze({'poses':self.poses},log)[1])

    def test_neighbor_particle_failure_also_fails_pose(self):
        log = self.log()
        line = next(s for s in log.splitlines() if '[order-check]' in s)
        extra = line.replace('effect_x=1227', 'effect_x=1230').replace('split=0', 'split=1')
        log = log.replace(line, line+chr(10)+extra,1)
        self.assertTrue(analyze.analyze({'poses':self.poses},log)[1])

    def test_off_split_is_baseline(self):
        poses = [dict(p,switch=False) for p in self.poses]
        log = self.log(split=1).replace('switch=True','switch=False')
        self.assertFalse(analyze.analyze({'poses':poses},log)[1])

    def test_crossing_and_parity_fail(self):
        for key in ('crossings','parity'):
            log = self.log().replace(key+'=0',key+'=1')
            self.assertTrue(analyze.analyze({'poses':self.poses},log)[1])

    def test_incomplete_telemetry_fails(self):
        log = self.log().replace('checked=1','')
        self.assertTrue(analyze.analyze({'poses':self.poses},log)[1])

    def test_flagged_investigation_captures_only_selected_pose(self):
        key = self.poses[1]['id']
        lines,poses = prepare.scene([self.mount],'gpu',True,shot_ids=[key],only_flagged=True)
        self.assertEqual([p['id'] for p in poses],[key])
        self.assertEqual([s for s in lines if s.startswith('shot ')],['shot '+key])

    def test_ordinary_sweep_takes_only_samples(self):
        self.assertFalse(any(line.startswith('shot ') for line in self.lines))

class AllocationTests(unittest.TestCase):
    def rows(self):
        return [dict(run=f'gpu-{switch}-{slot}-{arm}',tag=f'gpu.{scene}',
                     alloc_per_frame=2 if arm=='new' else 1,gc0=1,gc1=0,gc2=0)
                for switch in ('false','true') for slot,arm in enumerate(('base','new','new','base'),1)
                for scene in ('large','britain','effects') for window in range(2)]

    def test_allocation_report(self):
        self.assertIn('+1',alloc.report(self.rows()))

    def test_missing_window_rejected(self):
        with self.assertRaises(ValueError): alloc.report(self.rows()[:-1])

if __name__ == '__main__': unittest.main()
