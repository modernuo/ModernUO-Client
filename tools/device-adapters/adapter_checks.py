"""Device evidence validators. No launch paths and no success from Boolean reports."""
import csv
import hashlib
import json
from pathlib import Path
import re
import struct
import zlib

REQUIREMENTS = {
    'R01': ('gpu-mip-copy', 'gpu-parity-depth-device'),
    'R02': ('native-allocation-JIT-AOT', 'cold-lru-decode-worker'),
    'R03': ('four-client-memory', 'nodev'),
    'R04': ('retry-warmup-races', 'baked33-and-retirement', 'transition-telemetry'),
    'R05': ('routing-10000-1000',),
}
REQUIREMENTS = {name: job for job, names in REQUIREMENTS.items() for name in names}
PARITY_CASES = ('same-tile', 'adjacent', 'x-wrap', 'ranks', 'behind', 'ahead',
                'spectral', 'faded', 'effects-off', 'transparent-effect',
                'shadow-clamp-low', 'shadow-clamp-high', 'cot-opaque',
                'cot-hole', 'cot-faded-ring', 'strict-meshed', 'baked-alpha')


def need(condition, message):
    if not condition:
        raise ValueError(message)


def inside(root, name):
    root = Path(root).resolve()
    path = (root/str(name)).resolve()
    need(path.is_relative_to(root),
         'evidence path must stay inside this invocation')
    return path


def nonempty(root, name):
    path = inside(root, name)
    need(path.is_file() and path.stat().st_size > 0, 'missing/empty evidence: '+str(name))
    return path


def number(row, key):
    value = float(row[key])
    need(value == value and abs(value) != float('inf'), 'non-finite '+key)
    return value


def integer(row, key):
    value = number(row, key)
    need(value == int(value), 'noninteger '+key)
    return int(value)


def read_rows(path):
    with Path(path).open(newline='', encoding='utf-8-sig') as stream:
        rows = list(csv.DictReader(stream))
    need(rows, 'empty chronological CSV: '+str(path))
    return rows


def atlas_chain(path):
    data=Path(path).read_bytes()
    need(len(data)>=32,'truncated pack page')
    magic,version,kind,_=struct.unpack_from('<IHHQ',data)
    need(magic==0x4b415050 and version<=1,'not a supported immutable atlas page')
    if kind==0:
        logical=data[16:]
    elif kind==3:
        from compression import zstd
        chunk_bytes,logical_bytes,count=struct.unpack_from('<IQI',data,16)
        need(0<chunk_bytes<=1<<30 and 0<logical_bytes<=512*1024*1024 and
             count==(logical_bytes+chunk_bytes-1)//chunk_bytes,'bad atlas chunk header')
        sizes=struct.unpack_from('<'+'I'*count,data,32)
        offset=32+4*count
        chunks=[]
        for index,size in enumerate(sizes):
            need(size>0 and offset+size<=len(data),'truncated atlas compressed chunk')
            chunk=zstd.decompress(data[offset:offset+size])
            need(len(chunk)==min(chunk_bytes,logical_bytes-index*chunk_bytes),'atlas decoded size mismatch')
            chunks.append(chunk); offset+=size
        need(offset==len(data),'extra atlas compressed bytes')
        logical=b''.join(chunks)
    else:
        raise ValueError('unsupported atlas compression kind')
    width,height,mips,format_,length,_=struct.unpack_from('<HHHHII',logical)
    need(width>0 and height==width and 0<mips<=16 and len(logical)==16+length,'bad atlas page header')
    return width,mips,format_,logical[16:]


def mip_size(width,mip,format_):
    dim=max(1,width>>mip)
    if format_==1:
        return ((dim+3)//4)**2*16
    need(format_ in (0,2,3),'unsupported atlas pixel format')
    return dim*dim*{0:4,2:2,3:1}[format_]


def expand_5551(data):
    need(len(data)%2==0,'misaligned 5551 input')
    out=bytearray(len(data)*2)
    for index,(pixel,) in enumerate(struct.iter_unpack('<H',data)):
        channels=((pixel>>10)&31,(pixel>>5)&31,pixel&31)
        out[4*index:4*index+4]=bytes([(x<<3)|(x>>2) for x in channels]+[255 if pixel&0x8000 else 0])
    return bytes(out)


def check_mip_growth(root,growth,context):
    inventory=read_rows(growth/'retained.csv')
    requested=read_rows(growth/'requested.csv')
    completed=read_rows(growth/'completed.csv')
    wanted=set()
    layers={}
    for row in inventory:
        page,layer,mips=(integer(row,k) for k in ('page','layer','mips'))
        need(integer(row,'new_layers')>integer(row,'old_layers')>layer>=0,'not retained pre-growth layer')
        need(page not in layers and layer not in layers.values(),'duplicate retained page/layer')
        layers[page]=layer
        wanted.update((page,layer,mip) for mip in range(mips))
    def key(row):
        return tuple(integer(row,k) for k in ('page','layer','mip'))
    need(len(requested)==len(completed)==len(wanted)>0 and
         {key(r) for r in requested}=={key(r) for r in completed}==wanted,
         'every retained page/mip must have exactly one request and completion')
    request_map={key(r):r for r in requested}
    pack=Path(context['pack']).resolve()
    sources={}
    total=0
    for row in completed:
        page,layer,mip=key(row)
        request=request_map[key(row)]
        source=inside(pack,request['pack_file'])
        need(source.is_file(),'source is outside immutable CURRENT')
        file_hash=hashlib.sha256(source.read_bytes()).hexdigest()
        need(file_hash==request['pack_sha256']==row['pack_sha256'],'immutable source file hash differs')
        if source not in sources:
            sources[source]=atlas_chain(source)
        width,mips,format_,chain=sources[source]
        need(mip<mips and integer(request,'source_format')==format_,'source mip/format differs')
        offset=sum(mip_size(width,m,format_) for m in range(mip))
        size=mip_size(width,mip,format_)
        need(integer(request,'source_offset')==offset and integer(request,'source_bytes')==size,
             'source region is not the indicated immutable mip')
        expected=chain[offset:offset+size]
        if request['expanded']=='true':
            need(format_==2,'only 5551 can be expanded')
            expected=expand_5551(expected)
        else:
            need(request['expanded']=='false','invalid source expansion')
        actual=nonempty(root,row['gpu_file']).read_bytes()
        supplied=nonempty(root,row['expected_file']).read_bytes()
        need(actual==supplied==expected and len(actual)==integer(row,'bytes')==integer(request,'bytes'),
             'actual GPU mip differs from independently decoded immutable pack region')
        need(integer(row,'width')==integer(row,'height')==max(1,width>>mip) and
             integer(row,'differences')==0 and hashlib.sha256(actual).hexdigest()==row['gpu_sha256'],
             'GPU mip dimensions/digest/difference mismatch')
        total+=len(actual)
    need(any(integer(r,'mips')>1 for r in inventory),'mip0-only array cannot close all-mips gate')
    return dict(retained_pages=len(layers),page_mips=len(wanted),compared_bytes=total)


def check_routing(rows):
    need(rows, 'no routing observations')
    maximum = 0
    for row in rows:
        late = integer(row, 'late_bodies')
        effects = integer(row, 'effects')
        visits = integer(row, 'visits')
        need(late == 10000 and effects == 1000, 'actual 10000/1000 fixture not observed')
        need(0 < visits <= 3*late+effects, 'routing visit bound exceeded')
        need(number(row, 'routing_ticks') > 0 and number(row, 'render_ticks') >= 0,
             'routing/render attribution absent')
        need(integer(row, 'allocated_bytes') >= 0, 'allocation boundary absent')
        maximum = max(maximum, visits)
    return dict(frames=len(rows), maximum_visits=maximum, visit_bound=31000,
                routing_ticks=sum(number(r, 'routing_ticks') for r in rows),
                render_ticks=sum(number(r, 'render_ticks') for r in rows),
                allocated_bytes=sum(integer(r, 'allocated_bytes') for r in rows))


def routing_log(root):
    rows = []
    boundaries = set()
    windows=[]
    for path in Path(root).rglob('client.log'):
        for line in path.read_text(errors='replace').splitlines():
            if 'FRAMESTATS {' in line:
                window=json.loads(line.split('FRAMESTATS ',1)[1])
                if window.get('tag')=='routing-static-capture-through-run':windows.append(window)
            if '[routing-device]' not in line:
                continue
            fields = dict(re.findall(r'([a-z_]+)=([^\s]+)', line))
            if fields.get('renderer') != 'legacy':
                continue
            boundaries.add(fields.get('boundary'))
            need(integer(fields,'qpc_frequency')>0 and integer(fields,'static_visits')>=0 and
                 integer(fields,'visits')==sum(integer(fields,k) for k in ('scan_visits','body_visits','effect_visits')),
                 'routing/static boundary counters inconsistent')
            rows.append(dict(late_bodies=fields['late'], effects=fields['effects'],
                             visits=fields['visits'], routing_ticks=fields['route_ticks'],
                             render_ticks=integer(fields,'elapsed_ticks')-integer(fields,'route_ticks'),
                             allocated_bytes=fields['alloc_bytes']))
    need('static-capture-through-late' in boundaries,
         'routing/capture/static/run boundaries missing')
    result = check_routing(rows)
    need(len(windows)>=3 and all(integer(row,'frames')>0 and number(row,'alloc_per_frame')>=0 for row in windows),
         'actual complete routing timing/allocation windows absent')
    need(all(integer(row,key)>=0 for row in windows for key in ('gc0','gc1','gc2')),'routing collection counts absent')
    result['boundaries'] = sorted(boundaries)
    result['windows']=windows
    return result


def transition_rows(root):
    files = list(Path(root).rglob('transitions.csv'))
    need(files, 'chronological transition telemetry absent')
    rows = []
    for path in files:
        source = read_rows(path)
        previous = None
        for row in source:
            now, sequence = number(row, 'monotonic_ticks'), integer(row, 'update_sequence')
            present_sequence=integer(row,'present_sequence')
            need(previous is None or now >= previous[0] and sequence >= previous[1] and present_sequence>previous[2],
                 'transition time/update sequence moved backwards')
            need(row['effective_renderer'].lower() in ('gpu', 'legacy', 'compatibility'), 'invalid effective renderer')
            flags=[row[key].lower() in ('true','1') for key in ('present','held','loading')]
            need(any(flags),'presentation classification absent')
            need(integer(row,'duplicate_gameplay_updates')==0 and integer(row,'gameplay_updates')>=0,
                 'duplicate gameplay updates observed')
            need(integer(row, 'world_generation') >= 0 and integer(row, 'light_generation') >= 0,
                 'world/light generation missing')
            need(integer(row, 'live_bytes') >= 0 and integer(row, 'retiring_bytes') >= 0,
                 'resource byte accounting absent')
            for key in ('fitting_frames', 'not_before_ms', 'failure_count', 'demand',
                        'layer_old', 'layer_new', 'candidate_generation', 'candidate_width', 'candidate_height'):
                need(number(row, key) >= 0, 'invalid transition '+key)
            missing=integer(row,'missing')
            need(missing>=-1 and (missing!=-1 or row['demand_complete']=='0'),'invalid incomplete-demand sentinel')
            need(number(row,'monotonic_frequency')>0,'absolute monotonic frequency absent')
            if not flags[2] and (flags[0] or row['world_complete']=='1'):
                need(integer(row,'world_generation')==integer(row,'light_generation')>0,
                     'presented world/light content epochs differ or were never produced')
            if flags[0] and row['effective_renderer'].lower()=='gpu':
                need(row['world_complete']=='1','incomplete GPU content physically presented')
            need(row['saved_preference'].lower() in ('gpu','legacy','compatibility','auto','automatic'), 'saved preference missing')
            if flags[0] and not flags[1] and not flags[2] and row['effective_renderer'].lower()=='gpu':
                need(integer(row, 'world_generation') == integer(row, 'light_generation') and
                     integer(row, 'missing') == 0, 'incomplete/mixed-generation GPU present')
            previous = now, sequence, present_sequence
        rows.extend(source)
    need(len(rows) >= 3, 'insufficient frame chronology')
    return rows


RETRY_ARMS = ('retry-resize', 'retry-lower-tier', 'retry-no-previous', 'retry-deadline',
              'retry-fail-once', 'retry-fail-twice', 'retry-equipment')


def check_transition_captures(root, require_arms=True):
    files=list(Path(root).rglob('transitions.csv'))
    if require_arms:
        need(set(RETRY_ARMS)|{'baked33-retirement'} <= {p.parent.name for p in files},
             'transition capture arm coverage incomplete')
    count=0
    keys=('world_generation','light_generation','loading','world_complete','effective_renderer',
          'candidate_generation','screen_sha256','world_width','world_height','light_width','light_height','screen_width','screen_height')
    for path in files:
        rows=read_rows(path); retained={}; covered=0
        for row in rows:
            status=row.get('capture_status')
            need(status in ('off','captured','reused'), 'missing/exhausted transition capture coverage')
            if status=='off':
                need(integer(row,'capture_sequence')==0, 'inactive capture has evidence reference')
                continue
            sequence=integer(row,'present_sequence'); reference=integer(row,'capture_sequence')
            if row['world_complete']=='1' and row['loading']=='0':
                need((integer(row,'world_width'),integer(row,'world_height'))==
                     (integer(row,'light_width'),integer(row,'light_height')), 'complete world/light target dimensions differ')
            if status=='reused':
                need(row['held']=='1' and reference in retained and reference<sequence,
                     'held capture reference absent, forward or not held')
                need(all(row[k]==retained[reference][k] for k in keys), 'held capture reference has stale content/geometry')
            else:
                need(reference==sequence and reference not in retained, 'capture not tied to presentation sequence')
                for kind in ('world','light','screen'):
                    width,height=integer(row,kind+'_width'),integer(row,kind+'_height')
                    # A no-previous loading frame has no target to capture. Its full screen still
                    # has to decode, and the absent source must be explicit in this very row.
                    if kind!='screen' and width==height==0:
                        need(row['loading']=='1' and integer(row,kind+'_generation')==0,
                             'uncaptured composition target is not an absent loading source')
                        continue
                    need(width>0 and height>0, 'capture dimensions absent')
                    image=nonempty(root,str(path.parent/'transition-captures'/f'{sequence:06d}-{kind}.png'))
                    actual=png_pixels(image)
                    need(actual[:2]==(width,height), 'capture dimensions differ from presented '+kind)
                    if kind=='screen':
                        pixels=actual[3]
                        if actual[2]==3:pixels=b''.join(pixels[i:i+3]+bytes([255]) for i in range(0,len(pixels),3))
                        need(hashlib.sha256(pixels).hexdigest()==row['screen_sha256'], 'screen pixels differ from this presentation readback')
                    count+=1
                retained[reference]=row
            covered+=1
        need(covered>=3 and retained, 'insufficient captured presentation coverage in '+path.parent.name)
        need(any(r['loading']=='0' and r['world_complete']=='1' and r['capture_status']!='off' for r in rows),
             'full world/light presentation evidence absent in '+path.parent.name)
    return dict(decoded_captures=count, capture_arms=len(files))


def check_native(root):
    coverage = set()
    fatal_coverage=set()
    for path in Path(root).rglob('native-attachments.csv'):
        rows=read_rows(path)
        launch=json.loads(nonempty(root,str(path.parent/'launch.json')).read_text())
        status=json.loads(nonempty(root,str(path.parent/'status.json')).read_text())
        plan=launch['native_fault'].split(':')
        kind={'color':1,'depth':2,'msaa':3}[plan[0]]
        count=int(plan[1]); variant=launch['variant']
        need(count in (1,2) and variant in ('jit','aot'),'unknown native fault plan')
        if len(plan)==3 and plan[2]=='device-lost':
            log=nonempty(root,str(path.parent/'client.log')).read_text(errors='replace')
            need(status['rc']==0xDEAD and not status['timed_out'] and
                 'GPU device lost (FNA3D):' in log and 'exit code 0xDEAD' in log and
                 any(r['status']=='armed' and r['device_lost']=='true' for r in rows),
                 'fatal native device loss not observed')
            armed=next(r for r in rows if r['status']=='armed' and r['device_lost']=='true')
            token=f'MUOC_DEVTOOLS VK_ERROR_DEVICE_LOST attachment={kind} injection={integer(armed,"native_injections")+1}'
            need(integer(armed,'kind')==kind and re.search(re.escape(token)+r'(?!\d)',log),
                 'generic/unrelated TDR cannot prove the requested consumed native attachment fault')
            fatal_coverage.add((variant,kind)); continue
        need(status['rc']==(0 if count==1 else 0xDEAF) and not status['timed_out'],
             'native once/twice arm recovery/fatal policy failed')
        injected=[r for r in rows if r['status']=='injected']
        armed=[r for r in rows if r['status']=='armed']
        need(len(injected)==len(armed)==count and not any(r['status']=='invalid' for r in rows),
             'native injection attempts missing or invalid')
        for index,(before,after) in enumerate(zip(armed,injected),1):
            need(integer(before,'kind')==integer(after,'kind')==kind and
                 integer(before,'attempt')==integer(after,'attempt')==index and
                 integer(after,'native_injections')==integer(before,'native_injections')+1 and
                 after['callback_restored']=='true','native NULL/callback restoration failed')
        coverage.add((variant,kind,count))
    wanted={(variant,kind,count) for variant in ('jit','aot') for kind in (1,2,3) for count in (1,2)}
    need(wanted<=coverage and {(v,k) for v in ('jit','aot') for k in (1,2,3)}<=fatal_coverage,
         'JIT/AOT once/twice attachment/fatal matrix incomplete')
    return dict(native_NULL_arms=len(coverage),fatal_arms=len(fatal_coverage),variants=['jit','aot'])


def check_body_cycle(path):
    rows=read_rows(path)
    need({r['phase'] for r in rows}=={'selected','restored'},'animation cycle did not restore original body')
    selected=[r for r in rows if r['phase']=='selected']
    mapping={(integer(r,'index'),integer(r,'body'),integer(r,'action'),integer(r,'page')) for r in selected}
    need(len(mapping)==8 and {x[0] for x in mapping}==set(range(8)) and
         len({x[1] for x in mapping})==len({x[3] for x in mapping})==8,
         'animation cycle did not select eight distinct CURRENT body/page mappings')
    need(all(integer(r,'current_body')==integer(r,'body') for r in selected),'selected animation body was not actually applied')
    originals={integer(r,'original_body') for r in rows}
    need(len(originals)==1 and next(iter(originals))>0,'animation original body snapshot absent')
    need(integer(selected[0],'index')==0 and sum(integer(r,'index')==0 for r in selected)>=3,
         'animation cycle did not return to its first page twice')
    restored=[r for r in rows if r['phase']=='restored']
    need(restored and all(integer(r,'current_body')==integer(r,'original_body') and r['restored']=='1' for r in restored),
         'animation fixture original body was not restored')
    need(number(restored[-1],'monotonic_ticks')>number(selected[-1],'monotonic_ticks'),'animation restoration chronology invalid')
    return dict(first_page=next(x[3] for x in mapping if x[0]==0),body_pages=8,original_body=next(iter(originals)))


def check_workers(root):
    files=list(Path(root).rglob('page-faults.csv'))
    need(files,'actual decode/worker evidence absent')
    coverage=set();total=teardowns=attempts=0
    for path in files:
        rows=read_rows(path);total+=len(rows)
        launch=json.loads((path.parent/'launch.json').read_text())
        need(all(integer(r,'process_id')==launch['pid'] for r in rows),'worker evidence from another process')
        endings=[r for r in rows if r['status']=='workers-dispose-complete']
        need(endings and all(integer(r,'live_workers')==0 for r in endings),'page worker teardown did not complete')
        teardowns+=len(endings)
        body_file=path.parent/'body-cycle.csv'
        body=check_body_cycle(body_file) if body_file.exists() else None
        for eviction in (row for row in rows if row['status']=='lru-evicted' and row.get('source')=='anim' and
                         body and integer(row,'page')==body['first_page']):
            completed=[row for row in rows if row['status']=='worker-completed' and row.get('source')=='anim' and
                       row['source_file']==eviction['source_file'] and row['page']==eviction['page']]
            if (any(number(row,'timestamp_ticks')<number(eviction,'timestamp_ticks') for row in completed) and
                any(number(row,'timestamp_ticks')>number(eviction,'timestamp_ticks') for row in completed)):
                coverage.add('anim-lru')
        fault=launch.get('page_fault')
        if fault:
            kind,page,count,*rest=fault.split(':');page=int(page)
            if kind=='decode':
                failed=[r for r in rows if r['status']=='decode-failed' and integer(r,'page')==page and r['source']=='art']
                need(len(failed)==int(count),'selected actual page decode did not fail requested count')
                baseline=failed[0]
                coverage.add('decode')
            elif kind=='stall':
                entered=[r for r in rows if r['status']=='stall-enter' and integer(r,'page')==page and r['source']=='art']
                released=[r for r in rows if r['status']=='stall-release' and integer(r,'page')==page and r['source']=='art']
                need(len(entered)==len(released)==int(count),'selected actual page stall enter/release absent')
                baseline=entered[0]
                for start,end in zip(entered,released):
                    need(integer(start,'injection')==integer(end,'injection') and
                         number(end,'timestamp_ticks')>number(start,'timestamp_ticks'),'stalled worker chronology invalid')
                    need(any(r['status']=='workers-dispose-enter' and
                         number(start,'timestamp_ticks')<number(r,'timestamp_ticks')<number(end,'timestamp_ticks') for r in rows) and
                         any(number(r,'timestamp_ticks')>number(end,'timestamp_ticks') for r in endings),
                         'GPU worker disposal was not entered while the selected worker was stalled')
                coverage.add('stall')
            after_fault=[row for row in endings if number(row,'timestamp_ticks')>number(baseline,'timestamp_ticks')]
            need(after_fault and all(integer(row,'handle_count')<=integer(baseline,'handle_count') and
                 integer(row,'process_threads')<=integer(baseline,'process_threads') for row in after_fault),
                 'native handles/threads increased after warmed selected-page worker teardown')
            if kind=='decode':
                probe=int(launch['lru_page'])
                need(probe!=page,'permanently failed decode page cannot be used as the healthy LRU probe')
                evictions=[r for r in rows if r['status']=='lru-evicted' and integer(r,'page')==probe and r['source']=='art']
                need(evictions and any(r['status']=='worker-completed' and integer(r,'page')==probe and r['source']=='art' and
                     r['source_file']==evictions[0]['source_file'] and
                     number(r,'timestamp_ticks')<number(evictions[0],'timestamp_ticks') for r in rows) and
                     any(r['status']=='worker-completed' and integer(r,'page')==probe and r['source']=='art' and
                     r['source_file']==evictions[0]['source_file'] and
                     number(r,'timestamp_ticks')>number(evictions[0],'timestamp_ticks') for r in rows),
                     'selected actual cold LRU page was not evicted and reloaded')
                coverage.add('lru')
        if launch.get('construction_failures'):
            required=int(launch['construction_failures'])
            need(required>=2,'repeated native construction rollback requires at least two attempts')
            for attempt in range(1,required+1):
                same=[r for r in rows if integer(r,'attempt')==attempt]
                statuses={r['status'] for r in same}
                need({'construction-before','construction-injected','renderer-construction-failed',
                      'renderer-rollback-complete','construction-after'}<=statuses,'actual failed constructor/rollback sequence missing')
                before=next(r for r in same if r['status']=='construction-before')
                after=next(r for r in same if r['status']=='construction-after')
                need(number(after,'timestamp_ticks')>number(before,'timestamp_ticks') and
                     integer(after,'handle_count')<=integer(before,'handle_count') and
                     integer(after,'process_threads')<=integer(before,'process_threads'),
                     'native handles/threads increased across actual construction rollback')
                attempts+=1
            coverage.add('construction')
    need({'decode','stall','lru','anim-lru','construction'}<=coverage,
         'art/anim actual LRU/decode/stalled-worker/repeated-construction matrix incomplete')
    return dict(events=total,teardowns=teardowns,failed_native_constructions=attempts)


def png_pixels(path):
    data=Path(path).read_bytes()
    need(data[:8]==b'\x89PNG\r\n\x1a\n','capture is not PNG')
    offset=8; payload=[]; width=height=bpp=None; ended=False
    while offset<len(data):
        need(offset+12<=len(data),'truncated PNG chunk header')
        size=struct.unpack_from('>I',data,offset)[0]
        kind=data[offset+4:offset+8]; body=data[offset+8:offset+8+size]
        need(len(body)==size and offset+12+size<=len(data),'truncated PNG chunk')
        crc=struct.unpack_from('>I',data,offset+8+size)[0]
        need(zlib.crc32(kind+body)&0xffffffff==crc,'corrupt PNG capture')
        if kind==b'IHDR':
            need(offset==8 and size==13 and width is None,'invalid PNG header ordering')
            width,height,depth,color,compression,filter_,interlace=struct.unpack('>IIBBBBB',body)
            need(depth==8 and color in (2,6) and compression==filter_==interlace==0,'unsupported screenshot PNG')
            bpp=3 if color==2 else 4
        if kind==b'IDAT': payload.append(body)
        offset+=12+size
        if kind==b'IEND':
            need(size==0 and offset==len(data),'invalid PNG end/trailing bytes')
            ended=True
            break
    need(ended,'PNG end chunk absent')
    need(width and height and bpp and width*height<=64*1024*1024,'bad screenshot dimensions')
    raw=zlib.decompress(b''.join(payload))
    stride=width*bpp
    need(len(raw)==height*(stride+1),'PNG pixel stream length mismatch')
    previous=bytearray(stride); pixels=bytearray()
    for y in range(height):
        filter_=raw[y*(stride+1)]; current=bytearray(raw[y*(stride+1)+1:(y+1)*(stride+1)])
        need(filter_<=4,'unknown PNG filter')
        if filter_==0:
            pixels.extend(current);previous=current
            continue
        for x in range(stride):
            left=current[x-bpp] if x>=bpp else 0
            up=previous[x]; corner=previous[x-bpp] if x>=bpp else 0
            predictor=0
            if filter_==1: predictor=left
            if filter_==2: predictor=up
            if filter_==3: predictor=(left+up)//2
            if filter_==4:
                p=left+up-corner
                predictor=min((left,up,corner),key=lambda value:abs(p-value))
            current[x]=(current[x]+predictor)&255
        pixels.extend(current);previous=current
    return width,height,bpp,bytes(pixels)


def check_parity(root):
    traces=list(Path(root).rglob('parity-trace.csv'))
    need(traces,'actual per-object GPU/Legacy parity traces absent')
    groups={}; captures={}; replacements=0
    for path in traces:
        for row in read_rows(path):
            case,renderer,effect_list=row['case'],row['renderer'],row['effects_list']
            need(case in PARITY_CASES and renderer in ('gpu','legacy') and effect_list in ('opaque','transparent'),
                 'unknown actual parity case/renderer/effect list')
            if row['submitted']!='1': continue
            need(row['alive']=='1','greyscale dead-character capture is void')
            dynamic,shadow,mesh,baked,hidden=(integer(row,key) for key in
                ('dynamic_bodies','dynamic_shadows','mesh_bodies','baked_matches','baked_hidden'))
            shown=dynamic+mesh if renderer=='legacy' else dynamic+baked-hidden
            need(0<=shown<=1 and 0<=shadow<=1 and 0<=hidden<=baked<=1,
                 'duplicate/invalid actual baked body or own-body shadow')
            key=case,renderer,effect_list
            groups.setdefault(key,{}).setdefault(integer(row,'frame'),[]).append(row)
            captures[key]=path.parent/'shots'/f'{case}-{effect_list}-{renderer}_gpu.png'
            replacements+=hidden if renderer=='gpu' else 0
    wanted={(case,renderer,effect_list) for case in PARITY_CASES
            for renderer in ('gpu','legacy') for effect_list in ('opaque','transparent')}
    need(wanted<=set(groups),'gpu parity tie/clamp/CoT/control/effect-list coverage incomplete')
    selected={}
    for key,frames in groups.items():
        case,renderer,effect_list=key
        complete=[]
        expected=7 if case=='ranks' else 2
        for rows in frames.values():
            if len(rows)!=expected or {integer(r,'index') for r in rows}!=set(range(expected)):continue
            if all(r['in_draw_table']==r['intersects_view']=='1' and
                   (integer(r,'dynamic_bodies')+integer(r,'mesh_bodies') if renderer=='legacy' else
                    integer(r,'dynamic_bodies')+integer(r,'baked_matches')-integer(r,'baked_hidden'))==1 for r in rows):
                complete.append(rows)
        need(complete,'actual parity bodies never completely submitted: '+str(key))
        rows=max(complete,key=lambda values:number(values[0],'monotonic_ticks'))
        rows=sorted(rows,key=lambda row:integer(row,'index'))
        selected[key]=rows
        first,second=rows[:2]
        if case in ('adjacent','x-wrap'):
            need(integer(second,'x')==integer(first,'x')+1 and integer(second,'y')==integer(first,'y')-1,
                 'actual adjacent equal-sum fixture geometry absent')
            if case=='x-wrap':need(integer(first,'x')&15==15 and integer(second,'x')&15==0,'actual X wrap absent')
        else:
            need(integer(first,'x')==integer(second,'x') and integer(first,'y')==integer(second,'y'),
                 'same-tile fixture geometry absent')
        if renderer=='gpu' and case in ('behind','ahead'):
            need((integer(second,'body_key')>>7)-(integer(first,'body_key')>>7)==(-1 if case=='behind' else 1),
                 'actual one-primary-quantum difference absent')
        if renderer=='gpu' and case=='ranks':
            need(len({integer(row,'body_key')&7 for row in rows})>1,'actual packed rank differences absent')
        if renderer=='gpu' and case in ('spectral','faded'):
            need(integer(second,'dynamic_bodies')==integer(second,'baked_hidden')==1,
                 'late body did not actually replace its baked counterpart')
        if case.startswith('shadow-clamp-') and renderer=='gpu':
            need(any(integer(r,'dynamic_shadows')==1 and number(r,'shadow_window') in (0,1) for r in rows),
                 'actual clamped own-body shadow absent')
        if case=='strict-meshed':
            need(all(integer(r,'dynamic_bodies')==0 for r in rows),'strict meshed control unexpectedly dynamic')
        if case in ('faded','baked-alpha'):
            need(any(0<integer(r,'alpha')<255 for r in rows),'actual faded body absent')
    pixels_compared=0
    images={}
    for case in PARITY_CASES:
        for effect_list in ('opaque','transparent'):
            gpu=png_pixels(nonempty(root,str(captures[case,'gpu',effect_list])))
            legacy=png_pixels(nonempty(root,str(captures[case,'legacy',effect_list])))
            need(gpu==legacy,'paired full-world GPU/Legacy pixels differ: '+case+'/'+effect_list)
            need(gpu[0]>=64 and gpu[1]>=64 and len(set(gpu[3]))>1,'blank/trivial device screenshot')
            images[case,effect_list]=gpu
            pixels_compared+=gpu[0]*gpu[1]
    for effect_list in ('opaque','transparent'):
        need(len({images[case,effect_list] for case in ('cot-opaque','cot-hole','cot-faded-ring')})==3,
             'CoT art did not exercise distinct opaque/hole/faded-ring pixels')
    logs='\n'.join(path.read_text(errors='replace') for path in Path(root).rglob('client.log'))
    need('[order-check-pose-error]' not in logs and not re.search(r'\[order-check-pose-end\].*(?:overflow|errors)=[1-9]',logs),
         'order checker command/overflow errors')
    for case in PARITY_CASES:
        effects=0 if case=='effects-off' else 1
        need(re.search(r'\[device-fixture\] case='+re.escape(case)+r' bodies=\d+ effects='+str(effects)+r'\b',logs),
             'actual fixture effect count absent')
    need(replacements>0,'actual baked replacements were never submitted')
    return dict(cases=len(PARITY_CASES),capture_count=len(captures),pixels_compared=pixels_compared,
                replacements=replacements,trace_groups=len(selected),pixel_differences=0)


def check_memory(root):
    rows = read_rows(nonempty(root, 'memory.csv'))
    phases = {'memory-before', 'replacement', 'fallback', 'retry', 'clear', 'memory-after'}
    need(phases <= {r['phase'] for r in rows}, 'missing synchronized four-client phase')
    pids = {integer(r, 'pid') for r in rows}
    need(len(pids) == 4, 'exactly four client processes required')
    need(len(rows)%4==0,'partial four-client memory sample')
    previous_sample=-1;previous_stamp=-1
    for offset in range(0,len(rows),4):
        group=rows[offset:offset+4]
        sample=integer(group[0],'sample');stamp=integer(group[0],'monotonic_ns')
        need({integer(row,'pid') for row in group}==pids and len({row['phase'] for row in group})==1 and
             all(integer(row,'sample')==sample and integer(row,'monotonic_ns')==stamp for row in group),
             'memory sample must contain exactly one row per client at a shared phase/epoch')
        need(sample>previous_sample and stamp>=previous_stamp,'memory sample order moved backwards')
        previous_sample,previous_stamp=sample,stamp
    for phase in phases:
        need({integer(r, 'pid') for r in rows if r['phase'] == phase} == pids,
             'four clients did not overlap phase '+phase)
    for row in rows:
        for field in ('working_set_bytes', 'private_bytes', 'gpu_dedicated_bytes', 'gpu_shared_bytes'):
            need(integer(row, field) >= 0, 'missing OS memory sample '+field)
        need(integer(row, 'working_set_bytes') > 0 and integer(row, 'private_bytes') > 0,
             'client memory not measured')
    client_dirs={}
    for launch in Path(root).rglob('launch.json'):
        info=json.loads(launch.read_text())
        if info.get('pid') in pids:
            client_dirs[info['pid']]=launch.parent
    need(set(client_dirs)==pids,'memory samples are not bound to exactly four launched clients')
    for pid,directory in client_dirs.items():
        timeline=read_rows(directory/'transitions.csv')
        previous_ms=-1
        before_demand=None
        previous_layers=None
        for phase in ('memory-before','replacement','fallback','retry','clear','memory-after'):
            ready=nonempty(root,str(directory/'control'/f'{phase}.1.ready')).read_text().split(',')
            done=nonempty(root,str(directory/'control'/f'{phase}.1.done')).read_text().strip()
            need(int(ready[0])==pid,'barrier PID does not match memory client')
            ready_ms=float(ready[1]);done_ms=float(done)
            need(previous_ms<ready_ms<=done_ms,'memory barriers did not execute in order')
            previous_ms=ready_ms
            observed=[r for r in timeline if ready_ms-1000<=number(r,'monotonic_ticks')*1000/number(r,'monotonic_frequency')<=done_ms+100]
            need(observed,'no actual client transition frame at synchronized '+phase)
            if phase=='fallback':
                need(any(r['effective_renderer'].lower() in ('legacy','compatibility') and r['world_complete']=='1' for r in observed),
                     'four-client fallback was not actually Compatibility')
            else:
                stable=[r for r in observed if r['effective_renderer'].lower()=='gpu' and r['world_complete']=='1' and r['missing']=='0']
                need(stable,'four-client '+phase+' did not present complete actual GPU content')
                state=stable[-1]
                if phase=='memory-before':
                    before_demand=integer(state,'demand');previous_layers=integer(state,'layer_new')
                if phase=='replacement':
                    need(integer(state,'layer_new')>previous_layers and integer(state,'demand')>before_demand,
                         'four-client GPU replacement did not grow retained capacity')
                if phase in ('clear','memory-after'):
                    need(integer(state,'demand')<=before_demand,'owned pressure did not clear to before-run demand')
        log=(directory/'client.log').read_text(errors='replace')
        barrier=log.rfind('[ECS] driver> devicebarrier clear')
        retry=log.rfind('[ECS] driver> devicebarrier retry')
        need(retry>=0 and barrier>retry and '[device-fixture-cleared]' in log[retry:barrier],
             'actual owned fixture clear was not observed before clear barrier')
    totals = {}
    for row in rows:
        totals.setdefault(row['sample'], [0,0,0,0])
        for i, field in enumerate(('working_set_bytes','private_bytes','gpu_dedicated_bytes','gpu_shared_bytes')):
            totals[row['sample']][i] += integer(row, field)
    return dict(clients=4, samples=len(totals), phases=sorted(phases),
                total_working_set_peak=max(v[0] for v in totals.values()),
                total_private_peak=max(v[1] for v in totals.values()),
                total_GPU_dedicated_peak=max(v[2] for v in totals.values()),
                total_GPU_shared_peak=max(v[3] for v in totals.values()),
                per_client={str(pid): {field:max(integer(r,field) for r in rows if integer(r,'pid')==pid)
                           for field in ('working_set_bytes','private_bytes','gpu_dedicated_bytes','gpu_shared_bytes')}
                           for pid in pids})


def check_equipment(root):
    files=list(Path(root).rglob('equipment.csv'))
    need(files,'actual owned equipment mutation/restoration snapshots absent')
    targets=[]
    for path in files:
        rows=read_rows(path)
        need({r['phase'] for r in rows}=={'before','equipped','mutated','restored'},
             'owned equipment phases incomplete or restoration failed')
        phases={phase:{integer(r,'slot'):r for r in rows if r['phase']==phase}
                for phase in ('before','equipped','mutated','restored')}
        slots=set(phases['before'])
        need(len(slots)==30 and len(rows)==120 and all(set(records)==slots for records in phases.values()),
             'full original equipment slot snapshots absent')
        changed=[]
        for slot in slots:
            before=phases['before'][slot]
            for phase in phases:
                row=phases[phase][slot]
                need(row['other_slots_unchanged']=='1' and all(row['before_'+field]==before['before_'+field]
                     for field in ('serial','graphic','hue')),'original equipment snapshot changed')
            equipped=phases['equipped'][slot]
            if integer(equipped,'after_serial')!=integer(before,'before_serial'):changed.append(slot)
            restored=phases['restored'][slot]
            need(restored['slot_matches_original']=='1' and all(restored['after_'+field]==before['before_'+field]
                 for field in ('serial','graphic','hue')),'original equipment was not fully restored')
        need(len(changed)==1,'owned equipment fixture must use exactly one initially empty slot')
        slot=changed[0]
        for other in slots-{slot}:
            for phase in ('equipped','mutated'):
                need(all(phases[phase][other]['after_'+field]==phases['before'][other]['before_'+field]
                         for field in ('serial','graphic','hue')), 'unrelated equipment slot actually changed')
        equipped=phases['equipped'][slot];mutated=phases['mutated'][slot]
        need(integer(equipped,'before_serial')==0 and integer(equipped,'owned_serial')>0 and
             integer(equipped,'after_serial')==integer(mutated,'after_serial')==integer(mutated,'owned_serial')==integer(equipped,'owned_serial'),
             'owned equipment fixture displaced real gear or lost its own serial')
        need((equipped['after_graphic'],equipped['after_hue'])!=(mutated['after_graphic'],mutated['after_hue']),
             'equipment graphic/hue did not actually mutate')
        need(max(number(r,'monotonic_ticks') for r in rows if r['phase']=='equipped')<=
             min(number(r,'monotonic_ticks') for r in rows if r['phase']=='mutated')<=
             min(number(r,'monotonic_ticks') for r in rows if r['phase']=='restored'), 'equipment chronology invalid')
        targets.append(slot)
    return dict(owned_equipment_fixtures=len(files),restored_original_slots=30*len(files),fixture_slots=targets)


def check_nodev(root):
    status = json.loads(nonempty(root, 'nodev-status.json').read_text())
    need(status['rc'] == 0 and not status['timed_out'], 'nodev startup/safety failed')
    need(status['external_input_rc'] == 0 and status['capture_count'] >= 2,
         'external server input and captures required')
    log = nonempty(root, status['log']).read_text(errors='replace')
    need(not re.search(r'Unhandled|FATAL|Exception', log, re.I), 'nodev fatal log')
    need(len(set(status['captures']))==len(status['captures'])==status['capture_count']>=2,
         'distinct before/after nodev captures required')
    trace = json.loads(nonempty(root, status['server_trace']).read_text())
    need(trace.get('pid')==status['pid'] and isinstance(trace.get('session_id'),str) and trace['session_id'],
         'nodev raw server trace PID/session absent')
    events=trace.get('events',[])
    need([event.get('operation') for event in events]==['login','alive','safety','logout'],
         'Boolean reports cannot prove actual nodev login/alive/safety/logout')
    previous=integer(status,'started_monotonic_ns')
    for event in events:
        need(event['pid']==status['pid'] and event['session_id']==trace['session_id'], 'server reply from another session')
        sent,received=integer(event,'request_monotonic_ns'),integer(event,'reply_monotonic_ns')
        need(previous<=sent<=received<=integer(status,'ended_monotonic_ns'),'nodev raw reply chronology invalid')
        previous=received
        raw=nonempty(root,event['raw_file']).read_bytes()
        need(hashlib.sha256(raw).hexdigest()==event['sha256'],'raw nodev reply digest differs')
        operation=event['operation']
        if operation=='login':
            need(event['command']=='login' and len(raw)>=37 and raw[0]==0x1B,'actual login-confirm packet absent')
        else:
            text=raw.decode('utf-8')
            if operation=='alive':
                need(event['command']=='[self get Alive Body' and 'Alive = True' in text and
                     re.search(r'Body = (?:0x[0-9a-fA-F]+|[1-9]\d*)',text),'actual alive/body property replies absent')
            if operation=='safety':
                need(event['command']=='[self get CantWalk' and 'CantWalk = False' in text,'actual safety property reply absent')
            if operation=='logout':
                need(event['command']=='logout' and re.search(r'disconnected|logged out|session closed',text,re.I),
                     'actual server logout/disconnect reply absent')
    metadata=status.get('capture_metadata',[])
    need({m['file'] for m in metadata}==set(status['captures']),'nodev capture provenance absent')
    for capture in metadata:
        need(capture['pid']==status['pid'] and capture['session_id']==trace['session_id'] and
             capture['window_handle']>0 and capture['source'] in ('PrintWindow','DesktopDuplication'),
             'capture did not identify the actual nodev process/window')
        need(integer(status,'started_monotonic_ns')<=integer(capture,'monotonic_ns')<=integer(status,'ended_monotonic_ns'),
             'capture predates current nodev invocation')
        width,height,bpp,pixels=png_pixels(nonempty(root,capture['file']))
        need(width==capture['width']>=64 and height==capture['height']>=64 and len(set(pixels))>1,
             'nodev image is blank/truncated or has wrong dimensions')
    return dict(captures=status['capture_count'], server_replies=4,
                process_id=status['pid'], duration_seconds=status['seconds'])


def validate_requirement(name, root, context):
    need(name in REQUIREMENTS, 'unknown requirement '+name)
    if name == 'gpu-mip-copy':
        files = list(Path(root).rglob('retained.csv'))
        need(files, 'GPU mip manifest absent')
        results=[check_mip_growth(root,path.parent,context) for path in files]
        return dict(generations=len(results),retained_pages=sum(r['retained_pages'] for r in results),
                    page_mips=sum(r['page_mips'] for r in results),compared_bytes=sum(r['compared_bytes'] for r in results))
    if name == 'gpu-parity-depth-device':
        return check_parity(root)
    if name == 'native-allocation-JIT-AOT':
        return check_native(root)
    if name == 'cold-lru-decode-worker':
        return check_workers(root)
    if name == 'routing-10000-1000':
        return routing_log(root)
    if name == 'four-client-memory':
        return check_memory(root)
    if name == 'nodev':
        return check_nodev(root)
    rows = transition_rows(root)
    if name == 'transition-telemetry':
        evidence=check_transition_captures(root)
        return dict(frames=len(rows), **evidence,
                    maximum_retiring_bytes=max(integer(r,'retiring_bytes') for r in rows))
    if name == 'retry-warmup-races':
        import runpy
        check=runpy.run_path(str(Path(__file__).with_name('retry_checks.py')))['check_retry_arm']
        observations=[json.loads(line) for line in nonempty(root,'barrier-observations.jsonl').read_text().splitlines()]
        results=[check(Path(root),arm,observations,globals()) for arm in RETRY_ARMS]
        return dict(frames=len(rows), arms=results)
    if name == 'baked33-and-retirement':
        fixtures=read_rows(nonempty(root,str(Path(root)/'baked33-retirement'/'baked33.csv')))
        submitted=[r for r in fixtures if integer(r,'pages')>=33 and integer(r,'instances')>=33 and
                   all(r[key]=='1' for key in ('in_draw_table','all_resident','submitted'))]
        need(submitted,'single actual >=33-page submitted/resident baked chunk absent')
        baked_timeline=read_rows(nonempty(root,str(Path(root)/'baked33-retirement'/'transitions.csv')))
        proof=submitted[0];presented=[r for r in baked_timeline if number(r,'monotonic_ticks')>=number(proof,'monotonic_ticks')]
        need(presented and presented[0].get('capture_status') in ('captured','reused') and
             number(presented[0],'monotonic_ticks')-number(proof,'monotonic_ticks')<=number(presented[0],'monotonic_frequency'),
             'submitted baked chunk has no corresponding captured presentation')
        observations=[json.loads(line) for line in nonempty(root,'fence-observations.jsonl').read_text().splitlines()]
        need(len(observations)>=2,'sequential actual-fence-controlled growth not observed')
        seen=set();chains={};last_observed=0
        for item in observations:
            held=nonempty(root,item['held'])
            need(item['client']=='baked33-retirement' and held.parent==Path(root)/'baked33-retirement'/'retirement',
                 'ordinary retirement evidence is from another arm')
            observed=integer(item,'monotonic_ns')
            need(observed>last_observed,'retirement observer chronology not ordered');last_observed=observed
            need(item.get('held_sha256')==hashlib.sha256(held.read_bytes()).hexdigest(), 'fence observation content changed')
            need('actual_signal=true' in held.read_text() and held.with_suffix('.release').is_file() and
                 held.with_suffix('.retired').is_file(),'missing actual signalled-fence hold/release/retire')
            before=dict(line.split('=',1) for line in held.read_text().splitlines())
            after=dict(line.split('=',1) for line in held.with_suffix('.retired').read_text().splitlines())
            serial=integer(before,'serial');size=integer(before,'bytes');owner=integer(before,'owner')
            last_serial,last_fence,growths=chains.get(owner,(0,0,0))
            need(serial>last_serial,'sequential growth copy serial did not increase')
            identity=(held.parent,owner,serial)
            need(identity not in seen,'duplicate ordinary retirement evidence');seen.add(identity)
            need(serial>0 and size>0 and owner>0 and integer(after,'owner')==owner and
                 integer(after,'serial')==serial and integer(after,'bytes')==size and after['actual_signal']=='true',
                 'actual fence owner/serial/bytes differ across held and retired states')
            retirements=read_rows(nonempty(root,str(held.parent/'resource-retirement.csv')))
            records=[r for r in retirements if integer(r,'owner')==owner and integer(r,'serial')==serial]
            need([r['status'] for r in records]==['release-requested','ordinary-released','fence-retired'],
                 'ordinary SDL release was not observed before fence retirement (retention-only proof is invalid)')
            requested,released,retired=records
            need(integer(requested,'texture')!=0 and all(r['texture']==requested['texture'] and integer(r,'bytes')==size for r in records) and
                 number(requested,'timestamp_ticks')<number(released,'timestamp_ticks')<number(before,'timestamp_ticks')<=
                 number(after,'timestamp_ticks')<=number(retired,'timestamp_ticks'), 'ordinary GPU texture release/fence chronology or identity differs')
            need(number(requested,'timestamp_ticks')>last_fence,'second growth overlapped prior texture retirement')
            chains[owner]=(serial,number(retired,'timestamp_ticks'),growths+1)
            timeline_path=held.parent.parent/'transitions.csv'
            if not timeline_path.is_file():timeline_path=held.parent/'transitions.csv'
            local=read_rows(nonempty(root,str(timeline_path)))
            need(any(number(requested,'timestamp_ticks')<=number(r,'monotonic_ticks')<=number(retired,'timestamp_ticks') and
                     integer(r,'retiring_bytes')>=size and r.get('capture_status') in ('captured','reused') for r in local),'retiring bytes not observed for the ordinarily released texture')
            need(number(local[-1],'monotonic_ticks')>=number(retired,'timestamp_ticks') and integer(local[-1],'retiring_bytes')==0,
                 'ordinary retirement did not drain before final presentation')
        need(any(count>=2 for serial,ticks,count in chains.values()),'two sequential growths from one renderer owner were not observed')
        need(any(integer(r,'retiring_bytes')>0 for r in rows) and
             integer(rows[-1],'retiring_bytes')==0, 'retiring resources not drained')
        return dict(baked_pages=max(integer(r,'pages') for r in submitted),ordinary_retirements=len(observations),
                    peak_retiring_bytes=max(integer(r,'retiring_bytes') for r in rows))
    raise ValueError('no validator for '+name)
