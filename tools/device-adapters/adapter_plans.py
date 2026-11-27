"""Concrete device scenes derived from immutable CURRENT; no account defaults."""
import hashlib
import json
from pathlib import Path
import struct


def select_pages(pack):
    data=(pack/'art/sprites.bin').read_bytes()
    if data[:4]!=b'SPRS' or struct.unpack_from('<H',data,6)[0]!=0:
        raise ValueError('CURRENT requires raw SPRS table')
    count=struct.unpack_from('<I',data,16)[0]
    if len(data)!=20+20*count:
        raise ValueError('unsupported CURRENT sprite layout')
    tiledata=(pack/'tiledata.bin').read_bytes()
    pages={}
    for index in range(0x4001,min(count,0x14000)):
        page,x,y,w,h,tx,ty,ow,oh,flags=struct.unpack_from('<5H2h3H',data,20+20*index)
        graphic=index-0x4000
        tileflags=struct.unpack_from('<Q',tiledata,28+0x4000*20+graphic*32)[0]
        if page!=0xffff and 0<w<=256 and 0<h<=256 and ow and oh and not tileflags&0x01000000:
            pages.setdefault(page,f'{graphic:04X}')
    if len(pages)<2:
        raise ValueError('CURRENT has fewer than two eligible static pages')
    return pages


def prefix():
    return ['say [setsaves false','say [self res','devicefixture clear',
            'say [self set cantwalk false','say [BenchFx stop','say [BenchFx champ clear',
            'fx 0','war off','say [self set map Felucca','say [go 100 100 0',
            'wait 3','winsize 960x540','viewport 960 540 0 0','zoom 2.5','light 00']


def suffix():
    return ['devicefixture clear','fx 0','window stop','say [self set cantwalk false','quit']


def parity_art(pack,config):
    sprites=(pack/'art/sprites.bin').read_bytes()
    tiles=(pack/'tiledata.bin').read_bytes()
    count=struct.unpack_from('<I',sprites,16)[0]
    selected=dict(config.get('parity_art',{}))
    for graphic in range(1,min(count-0x4000,0x10000)):
        page,x,y,w,h,tx,ty,ow,oh,flags=struct.unpack_from('<5H2h3H',sprites,20+(graphic+0x4000)*20)
        offset=28+0x4000*20+graphic*32
        tileflags=struct.unpack_from('<Q',tiles,offset)[0]
        height=tiles[offset+26]
        packflags=struct.unpack_from('<H',tiles,offset+28)[0]
        if page==0xffff or not w or not h or not ow or not oh or packflags&3 or tileflags&0x01000000:
            continue
        value=f'{graphic:04X}'
        if tileflags&8: selected.setdefault('translucent',value)
        if tileflags&0x20000: selected.setdefault('shadow',value)
        if height>5 and not tileflags&0x20000 and tileflags&0x10:
            selected.setdefault('cot',value); selected.setdefault('default',value)
    if not {'default','translucent','cot','shadow'}<=set(selected):
        raise ValueError('CURRENT lacks eligible parity art classes; supply validated parity_art overrides')
    return selected


def pressure(pages):
    return [f'fx 1 {graphic} 3 0 0 f' for graphic in pages.values()]


def prepare_runs(job,pack,out,config):
    """Writes reviewable generated scenes, and returns concrete process specs."""
    pages=select_pages(pack)
    if job!='R05' and len(pages)<25:
        raise ValueError('CURRENT lacks the25 simultaneous static-page pressure fixture')
    values=list(pages.values())
    art=config.get('fixture_art',values[0])
    effect=config.get('fixture_effect',values[1])
    out=Path(out); out.mkdir(parents=True,exist_ok=True)
    runs=[]
    def add(name,lines,timeout,build='new',env=None,renderer='gpu',settings=None,**extra):
        scene=out/(name+'.txt')
        scene.write_text('\n'.join(prefix()+lines+suffix())+'\n')
        hook=dict(MUOC_DEVICE_FIXTURES='1',MUOC_FRAMESTATS='1',MUOC_FRAMESTATS_ALLOC='1')
        hook.update(env or {})
        switches=dict(gpu_art_starvation=True,effect_mobile_order=True,legacy_instanced_sprites=True,
                      light_range=False,view_margin=True,view_margin_walk=True,light_occlusion=True,light_batch=True)
        switches.update(settings or {})
        runs.append(dict(id=name,build=build,renderer=renderer,timeout=timeout,
                         timing=job=='R05',
                         scene=dict(path=str(scene.resolve()),sha256=hashlib.sha256(scene.read_bytes()).hexdigest()),
                         settings=switches,env=hook,**extra))
    growth=dict(MUOC_GPU_ART_START_LAYERS='24',MUOC_GPU_ART_MAX_LAYERS='256')
    if job=='R01':
        for expanded in (False,True):
            env=dict(growth,MUOC_GPU_MIP_COPY_OUT='{out}/mip-readback',MUOC_GPU_ART_EXPAND='1' if expanded else '0')
            if expanded: env['MUOC_GPU_ART_START_LAYERS']='6'
            add('mip-expanded' if expanded else 'mip-native',
                ['setting quality high','wait 5']+pressure(dict(list(pages.items())[:7 if expanded else 25]))+
                ['wait 12','fx 0','wait 5'],70,env=env)
        eligible=parity_art(pack,config)
        cases=('same-tile','adjacent','x-wrap','ranks','behind','ahead','spectral',
               'faded','effects-off','transparent-effect','shadow-clamp-low','shadow-clamp-high',
               'cot-opaque','cot-hole','cot-faded-ring','strict-meshed','baked-alpha')
        lines=['zoom 1','setting anim_freeze true','setting effects_freeze true']
        for case in cases:
            category='shadow' if case.startswith('shadow-') else 'cot' if case.startswith('cot-') else 'translucent' if case=='baked-alpha' else 'default'
            for effect_list in ('opaque','transparent'):
                for renderer in ('gpu','legacy'):
                    label=f'{case}-{effect_list}-{renderer}'
                    lines += [f'renderer {renderer}',f'devicefixture parity {case} {eligible[category]} {effect} {effect_list}',
                              f'ordercheck begin {label}','wait 1.2',f'shot {label}',
                              'devicefixture inspect',f'ordercheck end {label}','devicefixture clear']
        add('parity-ties',lines,210,env={'MUOC_ORDER_CHECK':'1','MUOC_GOLDEN_DIR':'{out}/golden',
                                      'MUOC_DEVICE_PARITY_TRACE':'{out}/parity-trace.csv'})
    elif job=='R02':
        for build in ('jit','new'):
            for kind in ('color','depth','msaa'):
                for count in (1,2):
                    add(f'{build}-{kind}-{count}',pressure(pages)+['wait 5','fx 0','wait 8'],24,
                        build=build,renderer='auto',env=dict(MUOC_GPU_ART_START_LAYERS='24',MUOC_GPU_ART_MAX_LAYERS='24',
                        MUOC_NATIVE_ATTACHMENT_FAULT=f'{kind}:{count}'),expected_exit_codes=[0] if count==1 else [0xDEAF])
                add(f'{build}-{kind}-fatal',pressure(pages)+['wait 5'],24,build=build,renderer='auto',
                    env=dict(MUOC_GPU_ART_START_LAYERS='24',MUOC_GPU_ART_MAX_LAYERS='24',
                             MUOC_NATIVE_ATTACHMENT_FAULT=f'{kind}:1:device-lost'),expected_exit_codes=[0xDEAD])
        first_page=int(config.get('cold_page',next(reversed(pages))))
        if first_page not in pages:raise ValueError('cold_page is not an eligible CURRENT static page')
        for fault in ('decode','stall','construction'):
            env=dict(MUOC_GPU_ART_START_LAYERS='6',MUOC_GPU_ART_MAX_LAYERS='6',
                     MUOC_GPU_PAGE_FAULT_OUT='{out}/page-faults.csv')
            if fault=='construction':
                env['MUOC_GPU_CONSTRUCTION_FAILS']='2'
            else:
                env['MUOC_GPU_PAGE_FAULT']=f'{fault}:{first_page}:1'+(':3000' if fault=='stall' else '')
                env.update(MUOC_GPU_PAGE_FAULT_ARM_FILE='{control}/page-fault.arm',MUOC_GPU_PAGE_FAULT_SOURCE='art',
                           MUOC_DEVICE_PAUSE='before-page-fault',MUOC_DEVICE_PAUSE_TIMEOUT_MS='30000')
            if fault=='stall':
                add('worker-stall',['devicebarrier before-page-fault']+pressure({first_page:pages[first_page]})+
                    ['wait 0.3']+pressure({page:graphic for page,graphic in pages.items() if page!=first_page})+
                    ['wait 6','fx 0','wait 3'],30,renderer='auto',env=env)
                continue
            lines=(['devicebarrier before-page-fault'] if fault=='decode' else [])
            lines+=pressure({first_page:pages[first_page]})+['wait 0.3']
            if fault=='decode':
                env.update(MUOC_DEVICE_ANIM='1',MUOC_DEVICE_ANIM_OUT='{out}/body-cycle.csv',
                           MUOC_GPU_ANIM_START_LAYERS='2',MUOC_GPU_ANIM_MAX_LAYERS='2')
                cycle=['wait 1','deviceanim auto','wait 1']
                for iteration in range(2):
                    for body in range(7):cycle+=['deviceanim next','wait 1']
                    cycle+=['deviceanim first','wait 2']
                cycle+=['deviceanim restore','wait 1']
                probe=next(page for page in reversed(pages) if page!=first_page)
                others=dict((page,graphic) for page,graphic in pages.items() if page not in (first_page,probe))
                temporal=(['devicebarrier before-page-fault']+pressure({first_page:pages[first_page]})+
                    ['wait 1','fx 0','wait 0.2']+pressure({probe:pages[probe]})+['wait 1','fx 0','wait 0.2']+
                    pressure(dict(list(others.items())[:8]))+['wait 2','fx 0','wait 0.2']+
                    pressure({probe:pages[probe]})+['wait 2','fx 0'])
                add('worker-decode',temporal+cycle,50,renderer='auto',env=env,lru_page=probe,
                    settings={'gpu_art_starvation':False})
                continue
            add('worker-'+fault,lines+pressure(pages)+['wait 6','fx 0','wait 12',
                'renderer legacy','wait 1','renderer gpu','wait 4','renderer legacy','wait 1',
                'renderer gpu','wait 4'],50,renderer='auto',env=env,settings={'gpu_art_starvation':False})
    elif job=='R03':
        for index in range(4):
            lines=['setting quality high','wait 3','devicebarrier memory-before',
                   ]+pressure(dict(list(pages.items())[:12]))+['wait 3','devicebarrier replacement']
            lines+=pressure(dict(list(pages.items())[12:]))+['wait 6','devicebarrier fallback','fx 0','devicefixture clear',
                  'wait 18','devicebarrier retry','devicefixture clear','fx 0','wait 3',
                  'devicebarrier clear','wait 3','devicebarrier memory-after']
            add(f'memory-{index}',lines,200,renderer='auto',env=dict(growth,MUOC_GPU_ART_START_LAYERS='6',MUOC_GPU_ART_MAX_LAYERS='24',
                MUOC_TRANSITION_TELEMETRY='{out}/transitions.csv'),
                memory_group=True)
        runs.append(dict(id='nodev',build='nodev',mode='nodev',renderer='auto',timeout=180,env={},
                         settings=dict(gpu_art_starvation=True,light_range=True,view_margin=False,
                                       view_margin_walk=False,light_occlusion=False,light_batch=False)))
    elif job=='R04':
        common=dict(growth,MUOC_TRANSITION_TELEMETRY='{out}/transitions.csv',
                    MUOC_TRANSITION_CAPTURE_DIR='{out}/transition-captures',MUOC_TRANSITION_CAPTURE_LIMIT='600',
                    MUOC_DEVICE_EVENTS='{out}/events.csv',MUOC_GPU_ART_MAX_LAYERS='24')
        for name in ('resize','lower-tier','no-previous','deadline','fail-once','fail-twice'):
            env=dict(common)
            if name=='no-previous': env['MUOC_DEVICE_NO_PREVIOUS']='1'
            if name=='deadline': env['MUOC_DEVICE_INCOMPLETE']='1'
            if name.startswith('fail-'): env['MUOC_NATIVE_ATTACHMENT_FAULT']='color:1' if name=='fail-once' else 'color:2'
            env.update(MUOC_DEVICE_PAUSE='retry-admitted,candidate-ready,compatibility-ready',
                       MUOC_DEVICE_PAUSE_TIMEOUT_MS='30000')
            lines=['setting quality high','wait 3']+pressure(pages)+['wait 7','fx 0','wait 5']
            release_policy=None
            if name=='resize':
                env['MUOC_DEVICE_PAUSE']+=',before-resize'
                lines+=['devicebarrier before-resize','winsize 1280x720','viewport 1280 720 0 0']
                release_policy='resize'
            if name=='lower-tier':
                env['MUOC_DEVICE_PAUSE']+=',before-tier'
                lines+=['devicebarrier before-tier','setting quality low']
                release_policy='lower-tier'
            if name=='deadline':
                # Once expiry has been observed, this arm has no recovery to wait for.
                lines=['setting quality high','wait 3']+pressure(pages)+['wait 3']
            else:lines+=['wait 18','setting world_renderer']
            add('retry-'+name,lines,70,renderer='auto',env=env,release_policy=release_policy,
                expected_exit_codes=[0xDEAF] if name=='fail-twice' else [0])
        equipment_env=dict(common,MUOC_DEVICE_EQUIPMENT='1',MUOC_DEVICE_EQUIPMENT_OUT='{out}/equipment.csv',
            MUOC_DEVICE_PAUSE='retry-admitted,compatibility-ready,before-equipment,after-equipment',
            MUOC_DEVICE_PAUSE_TIMEOUT_MS='30000')
        add('retry-equipment',['deviceequipment auto','wait 2']+pressure(pages)+
            ['wait 7','fx 0','wait 5','devicebarrier before-equipment','deviceequipment mutate',
             'devicebarrier after-equipment','deviceequipment restore','wait 3'],50,
            renderer='auto',env=equipment_env,release_policy='equipment')
        add('baked33-retirement',['setting quality high','wait 3']+pressure(dict(list(pages.items())[:25]))+
            ['wait 6','fx 0','wait 2','devicefixture baked33','wait 8',
            'devicefixture clear','wait 3']+pressure(pages)+['wait 8','fx 0','wait 12'],100,
            renderer='auto',env=dict(growth,MUOC_TRANSITION_TELEMETRY='{out}/transitions.csv',
                MUOC_TRANSITION_CAPTURE_DIR='{out}/transition-captures',MUOC_DEVICE_EVENTS='{out}/events.csv',
                MUOC_DEVICE_BAKED33='{out}/baked33.csv',MUOC_GPU_RETIRE_GATE='{out}/retirement'))
    elif job=='R05':
        add('routing-10000-1000',['zoom 1','presentcap off','loopidle off',
            f'devicefixture routing {art} {effect}','wait 3','window routing-static-capture-through-run',
            'wait 16','window stop','devicefixture inspect'],90,renderer='legacy',
            env={'MUOC_DEVICE_ROUTING':'1','MUOC_BENCH_NOSHOT':'1'})
    else:
        raise ValueError('unknown reserved job')
    (out/'generated-plan.json').write_text(json.dumps(dict(job=job,pages=pages,runs=runs),indent=2)+'\n')
    return runs
