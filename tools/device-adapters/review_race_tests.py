"""Regression fixtures for every independently reviewed retry-evidence bypass."""
import csv
import hashlib
import json
from pathlib import Path
import runpy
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
        def gate(stage,a,b):
            prefix=control/(stage+'.1')
            ready=Path(str(prefix)+'.ready');ready.write_text(f'123,{a},{a},1000')
            Path(str(prefix)+'.release').write_text('release')
            Path(str(prefix)+'.done').write_text(str(b));Path(str(prefix)+'.done-ticks').write_text(str(b))
            barriers.append(dict(client=arm,stage=stage,ready=ready.relative_to(self.root).as_posix(),
                                 ready_ticks=a,monotonic_ns=a*1000000,
                                 release_policy={'retry-resize':'resize','retry-lower-tier':'lower-tier','retry-equipment':'equipment'}.get(arm),
                                 ready_sha256=hashlib.sha256(ready.read_bytes()).hexdigest()))
        event(100,'compatibility-begin',1,1)
        if arm!='retry-fail-twice':gate('compatibility-ready',115,118)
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
            event(200,'retry-admitted',960,540);gate('retry-admitted',205,250)
        if arm in ('retry-resize','retry-no-previous','retry-fail-once'):gate('candidate-ready',350,360)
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
            event(240,'lower-tier-rejected',512<<20,256<<20);event(245,'compatibility-begin',1,1)
            event(260,'candidate-begin',3,size);gate('before-tier',210,230)
        elif arm=='retry-deadline':
            event(110,'candidate-begin',3,size);event(120,'candidate-rejected',3,size);event(1700,'deadline-loading',1600,1500)
        elif arm!='retry-fail-twice':event(300,'candidate-begin',3,size)
        if arm not in ('retry-deadline','retry-fail-twice'):
            event(400,'candidate-committed',3,size)
            if arm!='retry-lower-tier':event(410,'retry-committed',3,size)
        events.sort(key=lambda e:e['monotonic_ticks']);self.csv(directory/'events.csv',events)
        rows=[]
        for t in (110,150,220,401,420,1800):
            loading=arm in ('retry-deadline','retry-fail-twice') or arm=='retry-no-previous' and t==220
            rows.append(dict(monotonic_ticks=t,monotonic_frequency=1000,candidate_generation=generation,
                candidate_width=size>>32,candidate_height=size&0xffffffff,world_generation=0 if loading else t,
                light_generation=0 if loading else t,world_complete=0 if loading else 1,loading=int(loading),capture_status='captured'))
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
                next(e for e in events if e['event']==name)[field]=value
                self.csv(self.root/'retry-resize/events.csv',events)
                with self.assertRaises(ValueError):self.validate('retry-resize',barriers)
        for field,value in (('light_generation',1),('candidate_width',960),('capture_status','off')):
            events,rows,barriers=self.fixture('retry-resize')
            next(r for r in rows if r['monotonic_ticks']==401)[field]=value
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


if __name__=='__main__':unittest.main()
