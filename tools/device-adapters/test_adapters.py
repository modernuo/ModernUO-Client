"""Offline safety and evidence tests; never starts a client."""
import hashlib
import json
from pathlib import Path
import runpy
import struct
import tempfile
import unittest

HERE = Path(__file__).resolve().parent


class EvidenceTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = Path(self.tmp.name)
        self.api = runpy.run_path(str(HERE / 'adapter_checks.py'))

    def tearDown(self):
        self.tmp.cleanup()

    def test_timing_affinity_requires_exactly_one_core(self):
        runtime = runpy.run_path(str(HERE / 'adapter_runtime.py'))
        check = runtime['validate_affinity']
        for mask in (1, 2, 8):
            self.assertEqual(check(mask, timing=True), mask)
        self.assertEqual(check(3, timing=False), 3)
        for mask in (0, -1, True, '1', 3):
            with self.assertRaises(ValueError):
                check(mask, timing=True)

    def test_absent_evidence_never_passes(self):
        for requirement in self.api['REQUIREMENTS']:
            with self.subTest(requirement=requirement):
                with self.assertRaises((ValueError, OSError)):
                    self.api['validate_requirement'](requirement, self.root, {})

    def test_artifacts_cannot_escape_output(self):
        for name in ('../secret', '/secret', 'a/../../secret'):
            with self.assertRaises(ValueError):
                self.api['inside'](self.root, name)


    def test_routing_enforces_real_workload_and_visit_limit(self):
        check = self.api['check_routing']
        with self.assertRaises(ValueError):
            check([dict(late_bodies=9999, effects=1000, visits=1)])
        with self.assertRaises(ValueError):
            check([dict(late_bodies=10000, effects=1000, visits=31001)])
        self.assertEqual(check([dict(late_bodies=10000, effects=1000,
                                     visits=31000, frames=5,
                                     routing_ticks=100, render_ticks=200,
                                     allocated_bytes=0)])['maximum_visits'], 31000)

    def test_routing_device_log_requires_three_real_allocation_timing_windows(self):
        route='[routing-device] renderer=legacy boundary=static-capture-through-late sample=1 late=10000 effects=1000 scan_visits=10000 body_visits=20000 effect_visits=1000 static_visits=2 visits=31000 bound=31000 route_ticks=100 elapsed_ticks=200 alloc_bytes=0 qpc_frequency=1000 qpc=1'
        windows=[dict(tag='routing-static-capture-through-run',window=i,frames=100,seconds=5,alloc_per_frame=0,
                      gc0=0,gc1=0,gc2=0) for i in range(1,4)]
        path=self.root/'client.log'
        path.write_text(route+'\n'+'\n'.join('FRAMESTATS '+json.dumps(row) for row in windows))
        self.assertEqual(len(self.api['routing_log'](self.root)['windows']),3)
        path.write_text(route)
        with self.assertRaises(ValueError):self.api['routing_log'](self.root)

    def test_four_accounts_must_be_distinct_staff_and_not_owner_held(self):
        runtime = runpy.run_path(str(HERE/'adapter_runtime.py'))
        with self.assertRaises(ValueError):
            runtime['validate_accounts']([dict(user='same', staff=True)]*4, four=True)
        with self.assertRaises(ValueError):
            runtime['validate_accounts']([dict(user=str(i), staff=i!=3) for i in range(4)], four=True)

    def test_encryption_matches_client_and_requires_machine_key(self):
        runtime = runpy.run_path(str(HERE/'adapter_runtime.py'))
        self.assertEqual(runtime['encrypt_password']('test', 'HOST'), '1-3C2A2020')
        with self.assertRaises(ValueError):
            runtime['encrypt_password']('test', '')

    def test_failure_quarantine_is_not_released(self):
        runtime = runpy.run_path(str(HERE/'adapter_runtime.py'))
        hold = self.root/'a.owner-hold'
        hold.write_text('mine')
        runtime['release_quarantine']([hold], 'mine', verified=False)
        self.assertTrue(hold.exists())
        runtime['release_quarantine']([hold], 'other', verified=True)
        self.assertTrue(hold.exists())
        runtime['release_quarantine']([hold], 'mine', verified=True)
        self.assertFalse(hold.exists())

    def test_mixed_lane_ticket_order_and_parent_path_ownership(self):
        import os
        import time
        from unittest.mock import patch
        runtime=runpy.run_path(str(HERE/'adapter_runtime.py'))
        owns=runtime['owns_job']
        self.assertTrue(owns('lane=main job=C:/run/out pid=12 since=now','C:\\run\\out'))
        self.assertTrue(owns('lane=main job=/c/run/out pid=12 since=now','C:\\run\\out'))
        self.assertFalse(owns('job=C:/run/other pid=12','C:\\run\\out'))
        dirs=[self.root/'new',self.root/'old']
        for directory in dirs: directory.mkdir()
        queue=dirs[0]/'synthetic.q';queue.mkdir()
        older=queue/(str(time.time_ns()-1000000000)+'-12')
        older.write_text('lane=main job=old pid=12 ')
        observed=[]
        class OnceBudget:
            def wait_for(self,predicate,timeout,description):
                observed.append(predicate())
                raise TimeoutError(description)
        locks=runtime['AccountLocks'](dirs,[dict(user='synthetic')],self.root,OnceBudget())
        with patch.dict(os.environ,{'MUOC_TEST_USER':'parent'}):
            with self.assertRaises(TimeoutError): locks.acquire()
        self.assertEqual(observed,[False])
        self.assertFalse((dirs[0]/'synthetic.lock').exists())
        self.assertEqual(list(queue.iterdir()),[older])

    def test_actual_account_locks_preserve_parent_and_deny_either_owner_hold(self):
        import os
        from unittest.mock import patch
        runtime=runpy.run_path(str(HERE/'adapter_runtime.py'))
        directories=[self.root/'current',self.root/'legacy']
        for directory in directories:directory.mkdir()
        marker=f'parent job={self.root} pid=123 '
        for directory in directories:
            (directory/'inherited.lock').write_text(marker)
            (directory/'inherited.owner-hold').write_text(marker)
        with patch.dict(os.environ,{'MUOC_TEST_USER':'inherited'}):
            locks=runtime['AccountLocks'](directories,[dict(user='inherited')],self.root,runtime['Budget'](10))
            locks.acquire();locks.close()
        self.assertTrue(all((d/'inherited.lock').read_text()==marker for d in directories))
        for held_directory in directories:
            hold=held_directory/'synthetic.owner-hold';hold.write_text('owner')
            locks=runtime['AccountLocks'](directories,[dict(user='synthetic')],self.root,runtime['Budget'](10))
            with self.assertRaises(ValueError):locks.acquire()
            locks.close()
            self.assertEqual(hold.read_text(),'owner')
            self.assertTrue(all(not(d/'synthetic.lock').exists() for d in directories))
            hold.unlink()

    def test_partial_quarantine_and_new_foreign_hold_never_authorize_cleanup(self):
        import os
        from unittest.mock import patch
        runtime=runpy.run_path(str(HERE/'adapter_runtime.py'))
        directories=[self.root/'current',self.root/'legacy']
        for directory in directories:directory.mkdir()
        locks=runtime['AccountLocks'](directories,[dict(user='synthetic')],self.root,runtime['Budget'](10))
        original_open=Path.open
        foreign=directories[1]/'synthetic.owner-hold'
        def race(path,*args,**kwargs):
            if path==foreign and args and args[0]=='x' and not path.exists():
                with original_open(path,'w') as stream:stream.write('foreign owner')
            return original_open(path,*args,**kwargs)
        with patch.dict(os.environ,{'MUOC_TEST_USER':'parent'}),patch.object(Path,'open',race):
            with self.assertRaises(FileExistsError):locks.acquire()
        self.assertFalse(locks.acquired)
        self.assertEqual(locks.cleanup_accounts(),[])
        with self.assertRaises(ValueError):locks.authorizes(dict(user='synthetic'))
        locks.close()
        self.assertEqual(foreign.read_text(),'foreign owner')
        self.assertTrue((directories[0]/'synthetic.owner-hold').exists())
        foreign.unlink();(directories[0]/'synthetic.owner-hold').unlink()
        clean=runtime['AccountLocks'](directories,[dict(user='synthetic')],self.root,runtime['Budget'](10))
        clean.acquire();clean.authorizes(dict(user='synthetic'))
        foreign.write_text('new owner hold')
        with self.assertRaises(ValueError):clean.authorizes(dict(user='synthetic'))
        self.assertEqual(clean.cleanup_accounts(),[])
        clean.close()
        self.assertEqual(foreign.read_text(),'new owner hold')

    def test_every_client_teardown_attempts_after_first_failure(self):
        runtime=runpy.run_path(str(HERE/'adapter_runtime.py'))
        called=[]
        class Broken:
            def close(self):called.append('first');raise OSError('intentional')
        class Healthy:
            def close(self):called.append('second')
        with self.assertRaises(RuntimeError):runtime['close_clients']([Broken(),Healthy()])
        self.assertEqual(called,['first','second'])

    def test_fresh_invocation_scope_excludes_orphan_artifacts(self):
        runtime=runpy.run_path(str(HERE/'adapter_runtime.py'))
        orphan=self.root/'old-orphan';orphan.mkdir();(orphan/'retained.csv').write_text('old')
        fresh=runtime['fresh_evidence_dir'](self.root,'fresh')
        self.assertEqual(list(fresh.rglob('*')),[])
        with self.assertRaises(FileExistsError):runtime['fresh_evidence_dir'](self.root,'fresh')
        with self.assertRaises(ValueError):self.api['validate_requirement']('gpu-mip-copy',fresh,{})

    def test_current_rejects_parent_traversal(self):
        runtime = runpy.run_path(str(HERE/'adapter_runtime.py'))
        (self.root/'CURRENT').write_text('../outside')
        with self.assertRaises(ValueError):
            runtime['current_pack'](self.root)

    def test_mip_growth_requires_every_inventory_mip_and_independent_pack(self):
        import csv
        pack=self.root/'pack'
        pack.mkdir()
        page=pack/'page.bin'
        chain=bytes(range(20))
        page.write_bytes(struct.pack('<IHHQ',0x4b415050,1,0,0)+struct.pack('<HHHHII',2,2,2,0,20,0)+chain)
        growth=self.root/'growth'
        growth.mkdir()
        def rows(name,values):
            with (growth/name).open('w',newline='') as stream:
                writer=csv.DictWriter(stream,fieldnames=list(values[0]))
                writer.writeheader(); writer.writerows(values)
        rows('retained.csv',[dict(page=7,layer=0,mips=2,old_layers=1,new_layers=2,serial=1)])
        requests=[]; completed=[]
        for mip,(offset,size,dimension) in enumerate(((0,16,2),(16,4,1))):
            data=chain[offset:offset+size]
            gpu=growth/f'{mip}.gpu.bin'; gpu.write_bytes(data)
            expected=growth/f'{mip}.pack.bin'; expected.write_bytes(data)
            requests.append(dict(page=7,layer=0,mip=mip,width=dimension,height=dimension,bytes=size,
                                 source_offset=offset,source_bytes=size,source_format=0,expanded='false',
                                 pack_file=str(page),pack_sha256=hashlib.sha256(page.read_bytes()).hexdigest()))
            completed.append(dict(timestamp_ticks=1,serial=1,page=7,layer=0,mip=mip,width=dimension,height=dimension,
                                  format=0,bytes=size,differences=0,gpu_sha256=hashlib.sha256(data).hexdigest(),
                                  pack_sha256=requests[-1]['pack_sha256'],gpu_file=str(gpu),expected_file=str(expected)))
        rows('requested.csv',requests); rows('completed.csv',completed)
        result=self.api['check_mip_growth'](self.root,growth,dict(pack=str(pack)))
        self.assertEqual(result['page_mips'],2)
        rows('completed.csv',completed[:1])
        with self.assertRaises(ValueError):
            self.api['check_mip_growth'](self.root,growth,dict(pack=str(pack)))
        rows('completed.csv',completed)
        (growth/'0.gpu.bin').write_bytes(b'bad!')
        with self.assertRaises(ValueError):
            self.api['check_mip_growth'](self.root,growth,dict(pack=str(pack)))

    def test_positive_native_matrix_and_missing_attempt_rejected(self):
        import csv
        for variant in ('jit','aot'):
            for kind,name in enumerate(('color','depth','msaa'),1):
                for count in (1,2,3):
                    arm=self.root/f'{variant}-{kind}-{count}'
                    arm.mkdir()
                    fatal=count==3
                    plan=f'{name}:{1 if fatal else count}'+(':device-lost' if fatal else '')
                    (arm/'launch.json').write_text(json.dumps(dict(native_fault=plan,variant=variant)))
                    (arm/'status.json').write_text(json.dumps(dict(rc=0xDEAD if fatal else 0 if count==1 else 0xDEAF,timed_out=False)))
                    (arm/'client.log').write_text(f'GPU device lost (FNA3D): MUOC_DEVTOOLS VK_ERROR_DEVICE_LOST attachment={kind} injection=1; exit code 0xDEAD' if fatal else 'normal')
                    values=[]
                    for attempt in range(1,(1 if fatal else count)+1):
                        values.append(dict(timestamp_ticks=attempt,kind=kind,attempt=attempt,status='armed',
                                           native_injections=attempt-1,callback_restored='false',device_lost=str(fatal).lower()))
                        if not fatal:
                            values.append(dict(values[-1],status='injected',native_injections=attempt,callback_restored='true'))
                    with (arm/'native-attachments.csv').open('w',newline='') as stream:
                        writer=csv.DictWriter(stream,fieldnames=list(values[0])); writer.writeheader();writer.writerows(values)
        self.assertEqual(self.api['check_native'](self.root)['native_NULL_arms'],12)
        fatal_log=self.root/'aot-3-3'/'client.log';original=fatal_log.read_text()
        fatal_log.write_text('GPU device lost (FNA3D): unrelated TDR; exit code 0xDEAD')
        with self.assertRaises(ValueError):self.api['check_native'](self.root)
        fatal_log.write_text(original)
        (self.root/'aot-3-2'/'native-attachments.csv').unlink()
        with self.assertRaises(ValueError):
            self.api['check_native'](self.root)

    def make_transitions(self):
        import csv
        values=[]
        for frame in range(3):
            values.append(dict(present_sequence=frame+1,monotonic_ticks=frame+1,effective_renderer='gpu',saved_preference='auto',
                world_generation=1,light_generation=1,present=1,held=0,loading=0,demand=1,missing=0,layer_old=6,layer_new=12,
                live_bytes=128,retiring_bytes=64 if frame<2 else 0,fitting_frames=120,not_before_ms=5000,failure_count=1,
                candidate_width=960,candidate_height=540,candidate_generation=1,update_sequence=frame+1,
                gameplay_updates=frame+1,duplicate_gameplay_updates=0,monotonic_frequency=1000,world_complete=1,demand_complete=1))
        with (self.root/'transitions.csv').open('w',newline='') as stream:
            writer=csv.DictWriter(stream,fieldnames=list(values[0]));writer.writeheader();writer.writerows(values)
        return values

    def write_csv(self, path, rows):
        import csv
        with path.open('w',newline='') as stream:
            writer=csv.DictWriter(stream,fieldnames=list(rows[0]));writer.writeheader();writer.writerows(rows)

    def png(self, width=2, height=2):
        import zlib
        def chunk(kind,body):
            return struct.pack('>I',len(body))+kind+body+struct.pack('>I',zlib.crc32(kind+body)&0xffffffff)
        return (b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',width,height,8,6,0,0,0))+
                chunk(b'IDAT',zlib.compress((b'\0'+b'\0\x80\xff\xff'*width)*height))+chunk(b'IEND',b''))

    def capture_rows(self):
        rows=self.make_transitions()
        for row in rows:
            row.update(capture_status='captured',capture_sequence=row['present_sequence'],
                       world_width=2,world_height=2,light_width=2,light_height=2,screen_width=2,screen_height=2,
                       screen_sha256=hashlib.sha256(bytes([0,128,255,255])*4).hexdigest())
        self.write_csv(self.root/'transitions.csv',rows)
        directory=self.root/'transition-captures';directory.mkdir(exist_ok=True)
        for row in rows:
            for kind in ('world','light','screen'):
                (directory/f'{row["present_sequence"]:06d}-{kind}.png').write_bytes(self.png())
        return rows

    def test_transition_full_decoding_and_explicit_held_reference(self):
        rows=self.capture_rows();check=self.api['check_transition_captures']
        self.assertEqual(check(self.root,False)['decoded_captures'],9)
        rows[1].update(held=1,present=0,capture_status='reused',capture_sequence=1)
        self.write_csv(self.root/'transitions.csv',rows)
        self.assertEqual(check(self.root,False)['decoded_captures'],6)
        for change in ({'light_generation':9},{'screen_width':9},{'loading':1},
                       {'capture_sequence':3},{'capture_sequence':0},{'held':0},{'screen_sha256':'0'*64}):
            with self.subTest(change=change):
                altered=[dict(r) for r in rows];altered[1].update(change)
                self.write_csv(self.root/'transitions.csv',altered)
                with self.assertRaises(ValueError):check(self.root,False)

    def test_transition_rejects_missing_truncated_wrong_size_or_exhausted_coverage(self):
        check=self.api['check_transition_captures']
        for kind in ('world','light','screen'):
            for damage in ('missing','signature','no-end','wrong-size'):
                with self.subTest(kind=kind,damage=damage):
                    self.capture_rows();path=self.root/'transition-captures'/f'000002-{kind}.png'
                    if damage=='missing':path.unlink()
                    else:path.write_bytes(b'\x89PNG\r\n\x1a\n' if damage=='signature' else
                                          self.png()[:-12] if damage=='no-end' else self.png(3,2))
                    with self.assertRaises((ValueError,OSError)):check(self.root,False)
        for state in ('missing','exhausted'):
            rows=self.capture_rows();rows[1]['capture_status']=state
            self.write_csv(self.root/'transitions.csv',rows)
            with self.assertRaises(ValueError):check(self.root,False)
        self.capture_rows()
        with self.assertRaises(ValueError):check(self.root) # all race arms required
        rows=self.capture_rows();rows[1]['capture_sequence']=1
        self.write_csv(self.root/'transitions.csv',rows)
        with self.assertRaises(ValueError):check(self.root,False)

    def test_retry_rejects_reviewers_union_only_bypass(self):
        rows=self.make_transitions();rows[1]['loading']=1
        self.write_csv(self.root/'transitions.csv',rows)
        events=[dict(monotonic_ticks=1,event=name,count=1,value=999) for name in
                ('retry-admitted','resize-rejected','lower-tier-rejected','no-previous',
                 'deadline-loading','allocation-failed','equipment-mutated','equipment-restored')]
        events.append(dict(events[-3],count=2))
        self.write_csv(self.root/'events.csv',events)
        self.api['validate_requirement'].__globals__['check_equipment']=lambda root: {}
        with self.assertRaises(ValueError):
            self.api['validate_requirement']('retry-warmup-races',self.root,{})

    def test_positive_transition_rows_reject_duplicate_gameplay(self):
        rows=self.make_transitions()
        self.assertEqual(len(self.api['transition_rows'](self.root)),3)
        import csv
        rows[-1]['duplicate_gameplay_updates']=1
        with (self.root/'transitions.csv').open('w',newline='') as stream:
            writer=csv.DictWriter(stream,fieldnames=list(rows[0]));writer.writeheader();writer.writerows(rows)
        with self.assertRaises(ValueError):
            self.api['transition_rows'](self.root)

    def test_stale_light_is_rejected_for_shown_and_held_complete_frames(self):
        for held in (0,1):
            rows=self.make_transitions();rows[1].update(light_generation=0,held=held,present=1-held)
            self.write_csv(self.root/'transitions.csv',rows)
            with self.assertRaisesRegex(ValueError,'content epochs'):
                self.api['transition_rows'](self.root)

    def test_default_matrices_are_concrete_capped_and_fit_budgets(self):
        planner=runpy.run_path(str(HERE/'adapter_plans.py'))
        runtime=runpy.run_path(str(HERE/'adapter_runtime.py'))
        pack=self.root/'pack'; (pack/'art').mkdir(parents=True)
        count=0x4000+35
        sprites=bytearray(20+count*20)
        struct.pack_into('<IHHQI',sprites,0,0x53525053,1,0,0,count)
        tiles=bytearray(28+0x4000*20+35*32)
        for graphic in range(1,35):
            struct.pack_into('<5H2h3H',sprites,20+(0x4000+graphic)*20,graphic-1,0,0,16,16,0,0,16,16,0)
            offset=28+0x4000*20+graphic*32
            struct.pack_into('<Q',tiles,offset,8 if graphic==1 else 0x20000 if graphic==2 else 0x10)
            tiles[offset+26]=20
        (pack/'art/sprites.bin').write_bytes(sprites);(pack/'tiledata.bin').write_bytes(tiles)
        for job,cap in (('R01',720),('R02',900),('R03',720),('R04',900),('R05',600)):
            runs=planner['prepare_runs'](job,pack,self.root/job,{})
            for arm in runs:
                if arm.get('mode')!='nodev':
                    runtime['verify_scene'](Path(arm['scene']['path']),job=='R05')
                    self.assertIs(arm['timing'],job=='R05')
                else:
                    self.assertTrue(arm['settings']['gpu_art_starvation'])
                    self.assertTrue(arm['settings']['light_range'])
                    self.assertFalse(arm['settings']['view_margin'])
            total=sum(r['timeout'] for r in runs if not r.get('memory_group'))
            if job=='R03': total+=max(r['timeout'] for r in runs if r.get('memory_group'))
            self.assertLess(total+295,cap)

    def make_ordinary_retirements(self):
        arm=self.root/'baked33-retirement';arm.mkdir(exist_ok=True)
        retirement=arm/'retirement';retirement.mkdir(exist_ok=True)
        rows=self.make_transitions()
        for row,ticks in zip(rows,(3,8,11)):row['monotonic_ticks']=ticks
        for row in rows:row['capture_status']='captured'
        self.write_csv(arm/'transitions.csv',rows)
        (arm/'baked33.csv').write_text('frame,monotonic_ticks,pages,instances,chunk_first,in_draw_table,all_resident,submitted\n1,1,33,33,0,1,1,1\n')
        observations=[]
        for index in (1,2):
            held=retirement/f'retire-1-{index}.held';held.write_text(f'timestamp_ticks={3 if index==1 else 8}\nserial={index}\nbytes={index*32}\nowner=1\nactual_signal=true\n')
            held.with_suffix('.release').write_text('release')
            held.with_suffix('.retired').write_text(f'timestamp_ticks={4 if index==1 else 9}\nserial={index}\nbytes={index*32}\nowner=1\nactual_signal=true\n')
            observations.append(dict(held=held.relative_to(self.root).as_posix(),client='baked33-retirement',monotonic_ns=index,held_sha256=hashlib.sha256(held.read_bytes()).hexdigest()))
        (self.root/'fence-observations.jsonl').write_text('\n'.join(map(json.dumps,observations)))
        (retirement/'resource-retirement.csv').write_text('timestamp_ticks,owner,serial,texture,bytes,status\n1,1,1,1,32,release-requested\n2,1,1,1,32,ordinary-released\n5,1,1,1,32,fence-retired\n6,1,2,2,64,release-requested\n7,1,2,2,64,ordinary-released\n10,1,2,2,64,fence-retired\n')

    def test_positive_baked_chunk_and_two_real_fence_retirements(self):
        self.make_ordinary_retirements()
        result=self.api['validate_requirement']('baked33-and-retirement',self.root,{})
        self.assertEqual(result['ordinary_retirements'],2)
        (self.root/'baked33-retirement/retirement/retire-1-2.retired').unlink()
        with self.assertRaises(ValueError):
            self.api['validate_requirement']('baked33-and-retirement',self.root,{})

    def test_retention_only_cannot_prove_ordinary_texture_release(self):
        self.make_ordinary_retirements()
        path=self.root/'baked33-retirement/retirement/resource-retirement.csv'
        path.write_text(path.read_text().replace('ordinary-released','retained'))
        with self.assertRaisesRegex(ValueError,'ordinary SDL release'):
            self.api['validate_requirement']('baked33-and-retirement',self.root,{})

    def test_retirement_rejects_wrong_texture_owner_bytes_or_release_order(self):
        for field,value in (('texture',99),('owner',2),('bytes',1),('timestamp_ticks',4)):
            with self.subTest(field=field):
                self.make_ordinary_retirements();path=self.root/'baked33-retirement/retirement/resource-retirement.csv'
                records=self.api['read_rows'](path);records[1][field]=value
                self.write_csv(path,records)
                with self.assertRaises(ValueError):
                    self.api['validate_requirement']('baked33-and-retirement',self.root,{})

    def test_retirement_requires_sequential_same_owner_growth_and_observed_capture_interval(self):
        for damage in ('owner','overlap','wrong-arm','uncaptured'):
            with self.subTest(damage=damage):
                self.make_ordinary_retirements()
                arm=self.root/'baked33-retirement';directory=arm/'retirement'
                path=directory/'resource-retirement.csv';records=self.api['read_rows'](path)
                observations=[json.loads(line) for line in (self.root/'fence-observations.jsonl').read_text().splitlines()]
                if damage=='owner':
                    for row in records:
                        if row['serial']=='2':row['owner']=2
                    for suffix in ('.held','.retired'):
                        record=directory/('retire-1-2'+suffix)
                        record.write_text(record.read_text().replace('owner=1','owner=2'))
                    observations[1]['held_sha256']=hashlib.sha256((directory/'retire-1-2.held').read_bytes()).hexdigest()
                elif damage=='overlap':records[3]['timestamp_ticks']=4
                elif damage=='wrong-arm':observations[1]['client']='retry-resize'
                else:
                    rows=self.api['read_rows'](arm/'transitions.csv');rows[1]['capture_status']='off'
                    self.write_csv(arm/'transitions.csv',rows)
                self.write_csv(path,records)
                (self.root/'fence-observations.jsonl').write_text(chr(10).join(map(json.dumps,observations)))
                with self.assertRaises(ValueError):
                    self.api['validate_requirement']('baked33-and-retirement',self.root,{})

    def test_nodev_raw_replies_and_window_captures_reject_boolean_placeholder(self):
        import zlib
        def chunk(kind,body):
            return struct.pack('>I',len(body))+kind+body+struct.pack('>I',zlib.crc32(kind+body)&0xffffffff)
        png=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',64,64,8,6,0,0,0))
        png+=chunk(b'IDAT',zlib.compress((b'\0'+b'\0\x80\xff\xff'*64)*64))+chunk(b'IEND',b'')
        metadata=[]
        for index in range(2):
            filename=f'capture-{index}.png';(self.root/filename).write_bytes(png)
            metadata.append(dict(file=filename,pid=1234,session_id='synthetic',window_handle=1,
                                 source='PrintWindow',width=64,height=64,monotonic_ns=20+index))
        events=[]
        for index,(operation,command,reply) in enumerate((('login','login',b'\x1b'+bytes(36)),
             ('alive','[self get Alive Body',b'Alive = True\nBody = 400'),
             ('safety','[self get CantWalk',b'CantWalk = False'),('logout','logout',b'session closed'))):
            filename=operation+'.raw';(self.root/filename).write_bytes(reply)
            events.append(dict(operation=operation,command=command,pid=1234,session_id='synthetic',
                               request_monotonic_ns=2+index*2,reply_monotonic_ns=3+index*2,
                               raw_file=filename,sha256=hashlib.sha256(reply).hexdigest()))
        trace=dict(pid=1234,session_id='synthetic',events=events)
        (self.root/'trace.json').write_text(json.dumps(trace));(self.root/'client.log').write_text('startup complete')
        status=dict(pid=1234,rc=0,timed_out=False,external_input_rc=0,capture_count=2,
                    captures=[m['file'] for m in metadata],capture_metadata=metadata,server_trace='trace.json',
                    log='client.log',started_monotonic_ns=1,ended_monotonic_ns=100,seconds=1)
        (self.root/'nodev-status.json').write_text(json.dumps(status))
        self.assertEqual(self.api['check_nodev'](self.root)['server_replies'],4)
        (self.root/'trace.json').write_text(json.dumps(dict(login_reply=True,alive_reply=True,safety_reply=True,logout_reply=True)))
        with self.assertRaises(ValueError):self.api['check_nodev'](self.root)

    def test_four_client_memory_requires_actual_per_pid_transitions(self):
        import csv
        phases=('memory-before','replacement','fallback','retry','clear','memory-after')
        memory=[]
        for pid in range(100,104):
            client=self.root/str(pid);(client/'control').mkdir(parents=True)
            (client/'launch.json').write_text(json.dumps(dict(pid=pid)))
            timeline=[]
            for index,phase in enumerate(phases):
                stamp=(index+1)*1000
                timeline.append(dict(monotonic_ticks=stamp,monotonic_frequency=1000,
                    effective_renderer='legacy' if phase=='fallback' else 'gpu',world_complete=1,missing=0,
                    layer_new=6 if phase=='memory-before' else 24,demand=13 if phase=='replacement' else 1))
                (client/'control'/f'{phase}.1.ready').write_text(f'{pid},{stamp}')
                (client/'control'/f'{phase}.1.done').write_text(str(stamp+100))
                memory.append(dict(sample=index,monotonic_ns=stamp*1000000,phase=phase,pid=pid,
                                   working_set_bytes=1000,private_bytes=2000,gpu_dedicated_bytes=3000,gpu_shared_bytes=4000))
            (client/'client.log').write_text('[ECS] driver> devicebarrier retry\n[device-fixture-cleared] bodies=0 effects=0 baked_chunks=0\n[ECS] driver> devicebarrier clear')
            with (client/'transitions.csv').open('w',newline='') as stream:
                writer=csv.DictWriter(stream,fieldnames=list(timeline[0]));writer.writeheader();writer.writerows(timeline)
        memory.sort(key=lambda row:row['sample'])
        with (self.root/'memory.csv').open('w',newline='') as stream:
            writer=csv.DictWriter(stream,fieldnames=list(memory[0]));writer.writeheader();writer.writerows(memory)
        self.assertEqual(self.api['check_memory'](self.root)['clients'],4)
        memory[0]['pid']=memory[1]['pid']
        with (self.root/'memory.csv').open('w',newline='') as stream:
            writer=csv.DictWriter(stream,fieldnames=list(memory[0]));writer.writeheader();writer.writerows(memory)
        with self.assertRaises(ValueError):self.api['check_memory'](self.root)
        memory[0]['pid']=100
        with (self.root/'memory.csv').open('w',newline='') as stream:
            writer=csv.DictWriter(stream,fieldnames=list(memory[0]));writer.writeheader();writer.writerows(memory)
        path=self.root/'100'/'transitions.csv'
        path.write_text(path.read_text().replace('legacy','gpu'))
        with self.assertRaises(ValueError):self.api['check_memory'](self.root)

    def test_worker_chronology_requires_same_page_reload_and_per_attempt_no_leak(self):
        import csv
        files={}
        for index,kind in enumerate(('decode','stall','construction')):
            arm=self.root/kind;arm.mkdir()
            launch=dict(pid=100+index,page_fault=None,construction_failures=None,lru_page=8)
            values=[]
            def add(status,attempt=0,**extra):
                row=dict(timestamp_ticks=len(values)+1,page=7,injection=1,status=status,stall_ms=1,
                         thread=1,live_workers=0,process_threads=10,handle_count=100,replacement_page=-1,layer=-1,
                         attempt=attempt,process_id=100+index,private_bytes=1000,source='art',source_file='art/page.bin')
                row.update(extra);values.append(row)
            if kind=='construction':
                launch['construction_failures']='2'
                for attempt in (1,2):
                    for status in ('construction-before','construction-injected','renderer-construction-failed',
                        'workers-dispose-complete','renderer-rollback-complete','construction-after'):
                        add(status,attempt)
            else:
                launch['page_fault']=f'{kind}:7:1'+(':1' if kind=='stall' else '')
                if kind=='decode':add('decode-failed')
                else:add('stall-enter');add('workers-dispose-enter');add('stall-release')
                add('worker-completed',page=8);add('lru-evicted',page=8);add('worker-completed',page=8)
                if kind=='decode':
                    add('worker-completed',source='anim',source_file='anim/page.bin',page=9)
                    add('lru-evicted',source='anim',source_file='anim/page.bin',page=9)
                    add('worker-completed',source='anim',source_file='anim/page.bin',page=9)
                    selected=[0]+list(range(1,8))+[0]+list(range(1,8))+[0]
                    body_rows=[dict(monotonic_ticks=i+1,phase='selected',index=body,body=1000+body,action=0,
                                    page=9+body,original_body=400,current_body=1000+body,restored=0)
                               for i,body in enumerate(selected)]
                    body_rows.append(dict(body_rows[-1],phase='restored',monotonic_ticks=len(body_rows)+1,current_body=400,restored=1))
                    with (arm/'body-cycle.csv').open('w',newline='') as stream:
                        writer=csv.DictWriter(stream,fieldnames=list(body_rows[0]));writer.writeheader();writer.writerows(body_rows)
                add('workers-dispose-complete')
            (arm/'launch.json').write_text(json.dumps(launch))
            files[kind]=(arm/'page-faults.csv',values)
        def write(path,values):
            with path.open('w',newline='') as stream:
                writer=csv.DictWriter(stream,fieldnames=list(values[0]));writer.writeheader();writer.writerows(values)
        for path,values in files.values():write(path,values)
        self.assertEqual(self.api['check_workers'](self.root)['failed_native_constructions'],2)
        path,values=files['construction'];values[-1]['handle_count']=101;write(path,values)
        with self.assertRaises(ValueError):self.api['check_workers'](self.root)

    def test_owned_equipment_mutation_requires_all_original_slots_restored(self):
        import csv
        rows=[]
        for stamp,phase in enumerate(('before','equipped','mutated','restored'),1):
            for slot in range(30):
                owned=slot==5 and phase in ('equipped','mutated')
                rows.append(dict(monotonic_ticks=stamp,phase=phase,slot=slot,before_serial=0,
                    after_serial=1234 if owned else 0,before_graphic=0,after_graphic=100 if owned else 0,
                    before_hue=0,after_hue=1 if owned and phase=='mutated' else 0,owned_serial=1234,
                    slot_matches_original=0 if owned else 1,other_slots_unchanged=1))
        path=self.root/'equipment.csv'
        def write():
            with path.open('w',newline='') as stream:
                writer=csv.DictWriter(stream,fieldnames=list(rows[0]));writer.writeheader();writer.writerows(rows)
        write()
        self.assertEqual(self.api['check_equipment'](self.root)['restored_original_slots'],30)
        rows[-1]['after_serial']=5678;write()
        with self.assertRaises(ValueError):self.api['check_equipment'](self.root)

    def test_positive_parity_uses_actual_trace_counts_and_pixel_pairs(self):
        import csv
        import zlib
        def chunk(kind,body):
            return struct.pack('>I',len(body))+kind+body+struct.pack('>I',zlib.crc32(kind+body)&0xffffffff)
        png=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',64,64,8,6,0,0,0))
        png+=chunk(b'IDAT',zlib.compress((b'\0'+b'\0\x80\xff\xff'*64)*64))+chunk(b'IEND',b'')
        arm=self.root/'parity';(arm/'shots').mkdir(parents=True)
        (arm/'client.log').write_text('\n'.join(f'[device-fixture] case={case} bodies=2 effects={0 if case=="effects-off" else 1}' for case in self.api['PARITY_CASES']))
        rows=[]
        for case in self.api['PARITY_CASES']:
            for effect_list in ('opaque','transparent'):
                for renderer in ('gpu','legacy'):
                    image=png
                    if case.startswith('cot-'):
                        shade={'cot-opaque':1,'cot-hole':2,'cot-faded-ring':3}[case]
                        image=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',64,64,8,6,0,0,0))
                        image+=chunk(b'IDAT',zlib.compress((b'\0'+bytes((shade,128,255,255))*64)*64))+chunk(b'IEND',b'')
                    (arm/'shots'/f'{case}-{effect_list}-{renderer}_gpu.png').write_bytes(image)
                    for index in range(7 if case=='ranks' else 2):
                        strict=case=='strict-meshed'
                        rows.append(dict(case=case,renderer=renderer,frame=1,monotonic_ticks=1,index=index,
                            x=100,y=100,z=0,priority=0,depth=0,hue=3,alpha=178 if index and case in ('faded','baked-alpha') else 255,
                            mesh=int(strict),drawn_frame=1,dynamic_bodies=0 if strict else 1,
                            dynamic_shadows=1 if case.startswith('shadow-') else 0,
                            mesh_bodies=1 if strict and renderer=='legacy' else 0,
                            baked_matches=1 if renderer=='gpu' else 0,
                            baked_hidden=1 if renderer=='gpu' and not strict else 0,
                            submitted=1,alive=1,effects_list=effect_list,body_key=1,shadow_key=0,camera_key=1,
                            body_window=1,shadow_window=0))
                        rows[-1].update(in_draw_table=1,intersects_view=1)
                        rows[-1]['body_key']=4096+index
                        if case in ('adjacent','x-wrap'):
                            rows[-1]['x']=95+index;rows[-1]['y']=100-index
                        if index==1 and case in ('behind','ahead'):
                            rows[-1]['body_key']+=-128 if case=='behind' else 128
        path=arm/'parity-trace.csv'
        with path.open('w',newline='') as stream:
            writer=csv.DictWriter(stream,fieldnames=list(rows[0]));writer.writeheader();writer.writerows(rows)
        self.assertEqual(self.api['check_parity'](self.root)['capture_count'],68)
        rows[0]['dynamic_bodies']=2
        with path.open('w',newline='') as stream:
            writer=csv.DictWriter(stream,fieldnames=list(rows[0]));writer.writeheader();writer.writerows(rows)
        with self.assertRaises(ValueError):
            self.api['check_parity'](self.root)


ReviewRaceTests = runpy.run_path(str(HERE/'review_race_tests.py'))['ReviewRaceTests']

if __name__ == '__main__':
    unittest.main()
