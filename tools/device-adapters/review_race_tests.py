"""Regression fixtures for every independently reviewed retry-evidence bypass."""
import csv
import hashlib
import json
from pathlib import Path
import runpy
import struct
import tempfile
import unittest

HERE=Path(__file__).resolve().parent


class ReviewRaceTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.root=Path(self.temp.name)
        self.api=runpy.run_path(str(HERE/'adapter_checks.py'))
        self.check=runpy.run_path(str(HERE/'retry_checks.py'))['check_retry_arm']

    def tearDown(self):self.temp.cleanup()

    def csv(self,path,rows):
        with path.open('w',newline='') as stream:
            writer=csv.DictWriter(stream,fieldnames=list(rows[0]));writer.writeheader();writer.writerows(rows)

    def fixture(self,arm):
        directory=self.root/arm;directory.mkdir(exist_ok=True);control=directory/'control';control.mkdir(exist_ok=True)
        events=[];barriers=[];size=(960<<32)|540
        def event(t,name,count=0,value=0):events.append(dict(monotonic_ticks=t,event=name,count=count,value=value))
        def gate(stage,a,b,cancel=None,sequence=1):
            prefix=control/(stage+'.'+str(sequence))
            ready=Path(str(prefix)+'.ready');ready.write_text(f'123,{a},{a},1000')
            Path(str(prefix)+'.release').write_text('release')
            if cancel:
                Path(str(prefix)+'.cancelled').write_text(cancel);event(b+1,stage+'-cancelled',sequence)
            Path(str(prefix)+'.done').write_text(str(b));Path(str(prefix)+'.done-ticks').write_text(str(b))
            barriers.append(dict(client=arm,stage=stage,ready=ready.relative_to(self.root).as_posix(),
                                 ready_ticks=a,monotonic_ns=a*1000000,
                                 release_policy={'retry-resize':'resize','retry-lower-tier':'lower-tier','retry-equipment':'equipment'}.get(arm),
                                 ready_sha256=hashlib.sha256(ready.read_bytes()).hexdigest()))
        event(100,'compatibility-begin',1,100)
        if arm!='retry-fail-twice':gate('compatibility-ready',135,138)
        generation=3
        if arm in ('retry-fail-once','retry-fail-twice'):
            native=[]
            for i in range(1,2 if arm=='retry-fail-once' else 3):
                t=110+(i-1)*10
                event(t+2,'candidate-allocation-failed',i,size);event(t+4,'allocation-failed',i,i)
                native.extend([dict(timestamp_ticks=t+1,kind=1,attempt=i,status='armed',native_injections=i-1,callback_restored='false',device_lost='false'),
                               dict(timestamp_ticks=t+3,kind=1,attempt=i,status='injected',native_injections=i,callback_restored='true',device_lost='false')])
            self.csv(directory/'native-attachments.csv',native)
        if arm not in ('retry-deadline','retry-fail-twice'):
            initial_gen=2 if arm=='retry-fail-once' else 1
            event(130,'candidate-begin',initial_gen,size);event(139,'candidate-committed',initial_gen,size)
            event(200,'retry-admitted',960,540);gate('retry-admitted',205,242,'fallback') if arm=='retry-lower-tier' else gate('retry-admitted',205,250)
        if arm in ('retry-no-previous','retry-fail-once'):gate('candidate-ready',350,360)
        if arm=='retry-resize':gate('candidate-ready',350,380,'resize');gate('candidate-ready',392,398,sequence=2)
        if arm=='retry-no-previous':event(210,'no-previous',0)
        if arm=='retry-equipment':
            event(90,'equipment-equipped',1234,5);event(230,'equipment-mutated',1234,5);event(450,'equipment-restored',1234,5)
            gate('before-equipment',210,220);gate('after-equipment',235,430)
            gear=[]
            for phase,t in (('before',80),('equipped',89),('mutated',229),('restored',449)):
                for slot in range(30):
                    owned=slot==5 and phase in ('equipped','mutated')
                    gear.append(dict(monotonic_ticks=t,phase=phase,slot=slot,before_serial=0,after_serial=1234 if owned else 0,
                         before_graphic=0,after_graphic=100 if owned else 0,before_hue=0,after_hue=1 if owned and phase=='mutated' else 0,
                         owned_serial=1234,slot_matches_original=0 if owned else 1,other_slots_unchanged=1))
            self.csv(directory/'equipment.csv',gear)
        if arm=='retry-resize':
            event(300,'candidate-begin',2,size);event(370,'candidate-rejected',2,size)
            event(380,'resize-rejected',size,(1280<<32)|720);gate('before-resize',365,375)
            size=(1280<<32)|720;event(390,'candidate-begin',3,size)
        elif arm=='retry-lower-tier':
            event(240,'lower-tier-rejected',512<<20,256<<20);event(245,'compatibility-begin',1,245)
            event(260,'candidate-begin',3,size);gate('before-tier',210,230)
        elif arm=='retry-deadline':
            event(110,'candidate-begin',3,size);event(140,'candidate-rejected',3,size);event(1700,'deadline-loading',1600,1500)
        elif arm!='retry-fail-twice':event(300,'candidate-begin',3,size)
        if arm not in ('retry-deadline','retry-fail-twice'):
            event(400,'candidate-committed',3,size)
            if arm!='retry-lower-tier':event(410,'retry-committed',3,size)
        events.sort(key=lambda e:e['monotonic_ticks']);self.csv(directory/'events.csv',events)
        rows=[]
        for t in (50,60,70,115,125,140,150,220,411,420,1800):
            loading=(arm=='retry-deadline' and t>=1700 or arm=='retry-fail-twice' and t>=114 or
                     arm=='retry-fail-once' and 114<=t<139 or arm=='retry-no-previous' and t==220)
            target_gen=1 if t<200 else generation
            if arm=='retry-fail-once' and t>=139 and t<200:target_gen=2
            # Baseline uses the scene targets; compatibility and retry candidates have their own geometry.
            width,height=(size>>32,size&0xffffffff) if t>380 else (960,540)
            rows.append(dict(monotonic_ticks=t,monotonic_frequency=1000,candidate_generation=target_gen,
                candidate_width=width,candidate_height=height,world_width=width,world_height=height,light_width=width,light_height=height,world_generation=0 if loading else t,
                light_generation=0 if loading else t,world_complete=0 if loading else 1,loading=int(loading),capture_status='captured'))
        for i,row in enumerate(rows):
            row.update(present_sequence=i+1,effective_renderer='gpu',saved_preference='auto',present=0 if row['loading'] else 1,
                       held=0,update_sequence=i+1,gameplay_updates=i+1,duplicate_gameplay_updates=0,demand=1,missing=0,
                       layer_old=24,layer_new=48,live_bytes=128,retiring_bytes=0,fitting_frames=120,not_before_ms=0,
                       failure_count=0,demand_complete=1,screen_width=2,screen_height=2,capture_sequence=i+1,
                       screen_sha256=hashlib.sha256(bytes([0,128,255,255])*4).hexdigest())
            if row['loading']:row.update(world_width=0,world_height=0,light_width=0,light_height=0)
        if arm=='retry-fail-twice':rows=[r for r in rows if r['monotonic_ticks']<=125]
        self.csv(directory/'transitions.csv',rows)
        (directory/'launch.json').write_text(json.dumps(dict(arm=arm,pid=123,native_fault='color:1' if arm=='retry-fail-once' else 'color:2')))
        (directory/'status.json').write_text(json.dumps(dict(pid=123,rc=0xDEAF if arm=='retry-fail-twice' else 0,timed_out=False)))
        (directory/'client.log').write_text('World renderer setup failed: exit code 0xDEAF')
        barriers.sort(key=lambda o:o['monotonic_ns'])
        return events,rows,barriers

    def validate(self,arm,barriers):return self.check(self.root,arm,barriers,self.api)

    def test_all_seven_ordered_arm_fixtures(self):
        for arm in self.api['RETRY_ARMS']:
            with self.subTest(arm=arm):
                _,_,barriers=self.fixture(arm);self.assertEqual(self.validate(arm,barriers)['arm'],arm)

    def test_no_previous_and_deadline_payload_bypasses_are_rejected(self):
        for arm,name,field,value in (
            ('retry-no-previous','no-previous','count',1),
            ('retry-deadline','deadline-loading','count',1),
            ('retry-deadline','deadline-loading','value',999)):
            with self.subTest(arm=arm,field=field):
                events,_,barriers=self.fixture(arm)
                next(e for e in events if e['event']==name)[field]=value
                self.csv(self.root/arm/'events.csv',events)
                with self.assertRaises(ValueError):self.validate(arm,barriers)

    def test_each_arm_rejects_identical_times_and_unobserved_barriers(self):
        for arm in self.api['RETRY_ARMS']:
            with self.subTest(arm=arm):
                events,_,barriers=self.fixture(arm)
                for e in events:e['monotonic_ticks']=100
                self.csv(self.root/arm/'events.csv',events)
                with self.assertRaises(ValueError):self.validate(arm,barriers)
                _,_,barriers=self.fixture(arm)
                if arm!='retry-fail-twice':
                    with self.assertRaises(ValueError):self.validate(arm,[])
                    ready=next((self.root/arm/'control').glob('*.ready'))
                    ready.write_text('999,1,1,1000')
                    with self.assertRaises(ValueError):self.validate(arm,barriers)

    def test_candidate_payload_size_generation_and_capture_bypasses_are_rejected(self):
        for name,field,value in (('resize-rejected','count',1),('resize-rejected','value',1),
                                ('candidate-begin','count',0),('candidate-committed','count',2),
                                ('candidate-committed','value',(960<<32)|540),('retry-committed','count',99)):
            with self.subTest(name=name,field=field):
                events,_,barriers=self.fixture('retry-resize')
                next(e for e in events if e['event']==name and e['monotonic_ticks']>=200)[field]=value
                self.csv(self.root/'retry-resize/events.csv',events)
                with self.assertRaises(ValueError):self.validate('retry-resize',barriers)
        for field,value in (('light_generation',1),('candidate_width',960),('capture_status','off')):
            events,rows,barriers=self.fixture('retry-resize')
            next(r for r in rows if r['monotonic_ticks']==411)[field]=value
            self.csv(self.root/'retry-resize/transitions.csv',rows)
            with self.assertRaises(ValueError):self.validate('retry-resize',barriers)
        _,_,barriers=self.fixture('retry-resize')
        (self.root/'retry-resize/control/before-resize.1.done').unlink()
        with self.assertRaises(ValueError):self.validate('retry-resize',barriers)

    def test_equipment_mutation_after_warmup_or_commit_and_wrong_identity_rejected(self):
        for name,field,value in (('equipment-mutated','monotonic_ticks',350),
                                ('equipment-mutated','monotonic_ticks',420),
                                ('equipment-restored','monotonic_ticks',390),
                                ('equipment-mutated','count',5678),('equipment-mutated','value',6)):
            with self.subTest(name=name,field=field,value=value):
                events,_,barriers=self.fixture('retry-equipment')
                next(e for e in events if e['event']==name)[field]=value
                events.sort(key=lambda e:e['monotonic_ticks']);self.csv(self.root/'retry-equipment/events.csv',events)
                with self.assertRaises(ValueError):self.validate('retry-equipment',barriers)
        events,_,barriers=self.fixture('retry-equipment')
        gear=self.api['read_rows'](self.root/'retry-equipment/equipment.csv')
        for row in gear:
            if row['phase']=='mutated':row['monotonic_ticks']=350
        self.csv(self.root/'retry-equipment/equipment.csv',gear)
        with self.assertRaises(ValueError):self.validate('retry-equipment',barriers)

    def test_tier_native_fault_and_failure_count_bypasses_are_rejected(self):
        events,_,barriers=self.fixture('retry-lower-tier')
        next(e for e in events if e['event']=='lower-tier-rejected')['value']=512<<20
        self.csv(self.root/'retry-lower-tier/events.csv',events)
        with self.assertRaises(ValueError):self.validate('retry-lower-tier',barriers)
        for arm in ('retry-fail-once','retry-fail-twice'):
            for field,value in (('native_injections',0),('callback_restored','false'),('attempt',99),('timestamp_ticks',1)):
                with self.subTest(arm=arm,field=field):
                    _,_,barriers=self.fixture(arm);path=self.root/arm/'native-attachments.csv'
                    native=self.api['read_rows'](path);native[-1][field]=value;self.csv(path,native)
                    with self.assertRaises(ValueError):self.validate(arm,barriers)
        events,_,barriers=self.fixture('retry-fail-twice')
        next(e for e in events if e['event']=='allocation-failed')['count']=2
        self.csv(self.root/'retry-fail-twice/events.csv',events)
        with self.assertRaises(ValueError):self.validate('retry-fail-twice',barriers)


    def test_review_rejects_unrelated_resize_rejection_or_later_wrong_size_commit(self):
        for bypass in ('unrelated-rejection','other-final-candidate'):
            events,rows,barriers=self.fixture('retry-resize')
            if bypass=='unrelated-rejection':
                rejection=next(e for e in events if e['event']=='candidate-rejected')
                rejection.update(monotonic_ticks=395,count=3,value=(1280<<32)|720)
            else:
                size=(800<<32)|600
                events.append(dict(monotonic_ticks=399,event='candidate-rejected',count=3,value=(1280<<32)|720))
                events.append(dict(monotonic_ticks=400,event='candidate-begin',count=4,value=size))
                for e in events:
                    if e['event'] in ('candidate-committed','retry-committed') and e['monotonic_ticks']>=400:
                        e.update(count=4,value=size)
                        if e['event']=='candidate-committed':e['monotonic_ticks']=402
                for row in rows:
                    if row['monotonic_ticks']>=400:
                        row.update(candidate_generation=4,candidate_width=800,candidate_height=600,world_width=800,world_height=600,light_width=800,light_height=600)
            events.sort(key=lambda e:e['monotonic_ticks']);self.csv(self.root/'retry-resize/events.csv',events)
            self.csv(self.root/'retry-resize/transitions.csv',rows)
            with self.assertRaises(ValueError):self.validate('retry-resize',barriers)

    def test_review_rejects_false_expiry_postcommit_loading_and_wrong_equipment_slot(self):
        events,_,barriers=self.fixture('retry-deadline')
        next(e for e in events if e['event']=='deadline-loading').update(monotonic_ticks=150,count=1500)
        events.sort(key=lambda e:e['monotonic_ticks']);self.csv(self.root/'retry-deadline/events.csv',events)
        with self.assertRaises(ValueError):self.validate('retry-deadline',barriers)
        _,rows,barriers=self.fixture('retry-no-previous')
        next(r for r in rows if r['monotonic_ticks']==220)['monotonic_ticks']=415
        rows.sort(key=lambda r:r['monotonic_ticks']);self.csv(self.root/'retry-no-previous/transitions.csv',rows)
        with self.assertRaises(ValueError):self.validate('retry-no-previous',barriers)
        events,_,barriers=self.fixture('retry-equipment')
        for e in events:
            if e['event'].startswith('equipment-'):e['value']=6
        self.csv(self.root/'retry-equipment/events.csv',events)
        with self.assertRaisesRegex(ValueError,'actual mutated slot'):self.validate('retry-equipment',barriers)
        _,_,barriers=self.fixture('retry-equipment')
        path=self.root/'retry-equipment/equipment.csv';gear=self.api['read_rows'](path)
        next(r for r in gear if r['phase']=='mutated' and r['slot']=='6')['after_hue']=99
        self.csv(path,gear)
        with self.assertRaisesRegex(ValueError,'actually changed'):self.validate('retry-equipment',barriers)

    def test_review_rejects_candidate_barrier_before_admission_and_warmup_before_release(self):
        for bypass in ('early-barrier','early-warmup','wrong-target-size'):
            events,rows,barriers=self.fixture('retry-no-previous')
            if bypass=='early-barrier':
                ready=self.root/'retry-no-previous/control/candidate-ready.1.ready'
                ready.write_text('123,190,190,1000')
                ready.with_suffix('.done').write_text('195');ready.with_suffix('.done-ticks').write_text('195')
                observation=next(o for o in barriers if o['stage']=='candidate-ready')
                observation.update(ready_ticks=190,ready_sha256=hashlib.sha256(ready.read_bytes()).hexdigest())
            elif bypass=='early-warmup':
                next(e for e in events if e['event']=='candidate-begin' and e['monotonic_ticks']>200)['monotonic_ticks']=240
                events.sort(key=lambda e:e['monotonic_ticks']);self.csv(self.root/'retry-no-previous/events.csv',events)
            else:
                next(r for r in rows if r['monotonic_ticks']==411).update(light_width=640,light_height=360)
                self.csv(self.root/'retry-no-previous/transitions.csv',rows)
            with self.assertRaises(ValueError):self.validate('retry-no-previous',barriers)

    def test_exact_old_pause_cancellations_cannot_be_omitted(self):
        for arm,stage in (('retry-resize','candidate-ready'),('retry-lower-tier','retry-admitted')):
            events,_,barriers=self.fixture(arm)
            prefix=self.root/arm/'control'/(stage+'.1')
            if arm=='retry-resize':
                for suffix in ('.ready','.release','.done','.done-ticks','.cancelled'):Path(str(prefix)+suffix).unlink()
                barriers=[o for o in barriers if not o['ready'].endswith(stage+'.1.ready')]
            else:Path(str(prefix)+'.cancelled').unlink()
            events=[e for e in events if e['event']!=stage+'-cancelled']
            self.csv(self.root/arm/'events.csv',events)
            with self.assertRaises(ValueError):self.validate(arm,barriers)

    def test_commit_presentation_and_pre_admission_native_failure_must_be_captured(self):
        for arm,tick in (('retry-resize',411),('retry-lower-tier',411),('retry-fail-once',115),('retry-fail-once',140),('retry-fail-twice',125)):
            with self.subTest(arm=arm,tick=tick):
                _,rows,barriers=self.fixture(arm)
                next(r for r in rows if r['monotonic_ticks']==tick)['capture_status']='off'
                self.csv(self.root/arm/'transitions.csv',rows)
                with self.assertRaises(ValueError):self.validate(arm,barriers)
        _,rows,barriers=self.fixture('retry-no-previous')
        next(r for r in rows if r['monotonic_ticks']==411).update(loading=1,world_complete=0)
        self.csv(self.root/'retry-no-previous/transitions.csv',rows)
        with self.assertRaisesRegex(ValueError,'first post-commit'):self.validate('retry-no-previous',barriers)

    def test_early_deadline_cannot_hide_behind_a_forged_retry_start(self):
        events,_,barriers=self.fixture('retry-deadline')
        events.append(dict(monotonic_ticks=101,event='retry-started',count=-1400,value=1500))
        next(e for e in events if e['event']=='deadline-loading').update(monotonic_ticks=150,count=1550)
        events.sort(key=lambda e:e['monotonic_ticks']);self.csv(self.root/'retry-deadline/events.csv',events)
        with self.assertRaises(ValueError):self.validate('retry-deadline',barriers)

    def test_joint_transition_and_race_validation_including_fatal_and_cancelled_arms(self):
        import zlib
        def png(width,height):
            def chunk(kind,body):
                return struct.pack('>I',len(body))+kind+body+struct.pack('>I',zlib.crc32(kind+body)&0xffffffff)
            return (bytes([137,80,78,71,13,10,26,10])+chunk(b'IHDR',struct.pack('>IIBBBBB',width,height,8,6,0,0,0))+
                    chunk(b'IDAT',zlib.compress((bytes([0])+bytes([0,128,255,255])*width)*height))+chunk(b'IEND',b''))
        observations=[];cache={}
        for arm in self.api['RETRY_ARMS']:
            _,rows,barriers=self.fixture(arm);observations.extend(barriers)
            if arm=='retry-resize':baseline=[dict(r) for r in rows[:3]]
            captures=self.root/arm/'transition-captures';captures.mkdir(exist_ok=True)
            for row in rows:
                for kind in ('world','light','screen'):
                    size=row[kind+'_width'],row[kind+'_height']
                    if size==(0,0):continue
                    if size not in cache:cache[size]=png(*size)
                    (captures/f'{row["present_sequence"]:06d}-{kind}.png').write_bytes(cache[size])
        baked=self.root/'baked33-retirement';baked.mkdir();captures=baked/'transition-captures';captures.mkdir()
        self.csv(baked/'transitions.csv',baseline)
        for row in baseline:
            for kind in ('world','light','screen'):
                (captures/f'{row["present_sequence"]:06d}-{kind}.png').write_bytes(cache[row[kind+'_width'],row[kind+'_height']])
        (self.root/'barrier-observations.jsonl').write_text(chr(10).join(map(json.dumps,observations)))
        self.assertEqual(len(self.api['validate_requirement']('retry-warmup-races',self.root,{})['arms']),7)
        self.assertEqual(self.api['validate_requirement']('transition-telemetry',self.root,{})['capture_arms'],8)

if __name__=='__main__':unittest.main()
