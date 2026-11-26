"""Per-arm evidence for retry races; helpers are injected by adapter_checks."""


def check_retry_arm(root, arm, observations, api):
    need, read, integer, nonempty = (api[k] for k in ('need','read_rows','integer','nonempty'))
    directory=root/arm
    launch=api['json'].loads(nonempty(root,str(directory/'launch.json')).read_text())
    status=api['json'].loads(nonempty(root,str(directory/'status.json')).read_text())
    need(launch.get('arm')==arm and launch['pid']==status['pid'] and not status['timed_out'], 'retry arm launch identity/status mismatch')
    need(status['rc']==(0xDEAF if arm=='retry-fail-twice' else 0),'retry arm exit mismatch')
    events=read(nonempty(root,str(directory/'events.csv')))
    rows=read(nonempty(root,str(directory/'transitions.csv')))
    frequency=integer(rows[0],'monotonic_frequency')
    need(all(integer(r,'monotonic_frequency')==frequency for r in rows),'retry clock frequency changed')
    times=[integer(e,'monotonic_ticks') for e in events]
    need(all(a<b for a,b in zip(times,times[1:])),'retry event chronology must be strictly ordered')
    def selected(name, after=0):
        return [e for e in events if e['event']==name and integer(e,'monotonic_ticks')>after]
    def first(name, after=0):
        found=selected(name,after);need(found,'missing '+arm+' event '+name);return found[0]
    def stamp(e):return integer(e,'monotonic_ticks')
    def dimensions(e):
        value=integer(e,'value');return value>>32,value&0xffffffff
    def geometry(e):
        w,h=dimensions(e);need(0<w<=16384 and 0<h<=16384,'invalid candidate geometry');return w,h
    observed_arm=[o for o in observations if o['client']==arm]
    observed_times=[integer(o,'monotonic_ns') for o in observed_arm]
    need(all(t>0 for t in observed_times) and all(a<b for a,b in zip(observed_times,observed_times[1:])),
         'barrier observer chronology not strictly ordered')
    policy={'retry-resize':'resize','retry-lower-tier':'lower-tier','retry-equipment':'equipment'}.get(arm)
    need(all(o.get('release_policy')==policy for o in observed_arm),'barrier release policy does not match arm')
    barriers={}
    for ready in (directory/'control').glob('*.ready'):
        prefix=ready.with_suffix('');stage=ready.name.rsplit('.',2)[0]
        data=ready.read_text().split(',');need(len(data)==4,'barrier lacks absolute clock evidence')
        pid,ms,ticks,freq=map(int,data)
        done=int(nonempty(root,str(prefix.with_suffix(prefix.suffix+'.done-ticks'))).read_text())
        done_ms=int(nonempty(root,str(prefix.with_suffix(prefix.suffix+'.done'))).read_text())
        need(pid==launch['pid'] and freq==frequency and ticks<=done and ms<=done_ms,'barrier PID/clock/chronology mismatch')
        nonempty(root,str(prefix.with_suffix(prefix.suffix+'.release')))
        relative=ready.relative_to(root).as_posix()
        observed=[o for o in observations if o['client']==arm and o['ready']==relative]
        need(len(observed)==1 and observed[0]['stage']==stage and observed[0]['ready_ticks']==ticks and
             observed[0]['ready_sha256']==api['hashlib'].sha256(ready.read_bytes()).hexdigest(), 'barrier was not observed/released for this arm')
        barriers.setdefault(stage,[]).append((ticks,done))
    required={'compatibility-ready'}
    if arm not in ('retry-deadline','retry-fail-twice'):required.add('retry-admitted')
    if arm in ('retry-resize','retry-no-previous','retry-fail-once'):required.add('candidate-ready')
    if arm=='retry-resize':required.add('before-resize')
    if arm=='retry-lower-tier':required.add('before-tier')
    if arm=='retry-equipment':required.update(('before-equipment','after-equipment'))
    if arm=='retry-fail-twice':required.clear()
    need(required<=barriers.keys(),'required pause ready/release/done evidence absent in '+arm)
    attempts={};last_generation=0
    for e in events:
        name=e['event']
        if name not in ('candidate-begin','candidate-rejected','candidate-committed','candidate-allocation-failed'):continue
        generation=integer(e,'count');size=geometry(e)
        need(generation>0 and generation>=last_generation,'candidate identity moved backwards')
        last_generation=generation
        if name=='candidate-begin':
            if generation in attempts:need(attempts[generation][1]==size,'candidate identity reused at different dimensions')
            attempts[generation]=(stamp(e),size)
        elif name!='candidate-allocation-failed':
            need(generation in attempts and attempts[generation][0]<stamp(e) and attempts[generation][1]==size,
                 'candidate result has no matching begin/identity/size')
            if name=='candidate-committed':
                presented=[r for r in rows if integer(r,'monotonic_ticks')>=stamp(e) and
                           integer(r,'candidate_generation')==generation and r['world_complete']=='1' and r['loading']=='0']
                need(presented,'candidate commit never presented')
                row=presented[0]
                need((integer(row,'candidate_width'),integer(row,'candidate_height'))==size and
                     integer(row,'world_generation')==integer(row,'light_generation')>0,'candidate commit presented stale light or wrong size')
    begin=first('compatibility-begin')
    admissions=selected('retry-admitted')
    admission=admissions[0] if admissions else None
    if arm not in ('retry-deadline','retry-fail-twice'):
        need(admission is not None and stamp(begin)<stamp(admission),'retry admission missing or before fallback')
        need(integer(admission,'count')==960 and integer(admission,'value')==540,'admission dimensions differ from fixture')
        need(any(stamp(admission)<=a<=b for a,b in barriers['retry-admitted']),'admission pause predates actual admission')
    for e in selected('no-previous'):
        need(integer(e,'count')==0,'no-previous arm retained a complete world')
    if arm=='retry-no-previous':
        removed=first('no-previous',stamp(admission))
        need(any(stamp(removed)<=integer(r,'monotonic_ticks') and r['loading']=='1' and
                 integer(r,'world_generation')==integer(r,'light_generation')==0 for r in rows),'no-previous removal not presented as loading')
    for e in selected('deadline-loading'):
        need(integer(e,'value')==1500 and integer(e,'count')>=1500,'deadline event elapsed/required payload invalid')
    if arm=='retry-deadline':
        deadline=first('deadline-loading',stamp(begin))
        need(selected('candidate-rejected',stamp(begin)) and not selected('candidate-committed',stamp(begin)), 'deadline arm committed incomplete content')
        need(any(integer(r,'monotonic_ticks')>=stamp(deadline) and r['loading']=='1' for r in rows),'deadline loading not presented after expiry')
    if arm=='retry-resize':
        resize=first('resize-rejected',stamp(admission));old=integer(resize,'count')
        need((old>>32,old&0xffffffff)==(960,540) and dimensions(resize)==(1280,720),'resize rejection sizes wrong')
        old_candidates=[e for e in selected('candidate-begin',stamp(admission)) if stamp(e)<stamp(resize)]
        need(old_candidates and selected('candidate-rejected',stamp(old_candidates[0])),'old resize candidate was not warmed/rejected')
        new=first('candidate-begin',stamp(resize))
        need(integer(new,'count')>integer(old_candidates[-1],'count') and geometry(new)==(1280,720),'resize reused old candidate identity/size')
        need(any(stamp(old_candidates[0])<=a<=b<=stamp(resize) for a,b in barriers['before-resize']), 'resize mutation not inside paused candidate race')
    if arm=='retry-lower-tier':
        tier=first('lower-tier-rejected',stamp(admission))
        need(integer(tier,'count')==512<<20 and integer(tier,'value')==256<<20,'lower-tier rejection allowance payload wrong')
        need(not [e for e in selected('retry-committed',stamp(admission)) if stamp(e)<stamp(tier)],'lower tier changed after retry commit')
        first('compatibility-begin',stamp(tier))
        need(any(a<=stamp(tier)<=b for a,b in barriers['retry-admitted']) and
             any(stamp(admission)<=a<=b<=stamp(tier) for a,b in barriers['before-tier']), 'tier mutation outside admission pause')
    if arm in ('retry-resize','retry-no-previous','retry-fail-once','retry-equipment'):
        commit=first('retry-committed',stamp(admission))
        matching=[e for e in selected('candidate-committed',stamp(admission)) if stamp(e)<stamp(commit) and
                  e['count']==commit['count'] and e['value']==commit['value']]
        need(matching,'retry commit not tied to completed candidate identity/size')
    if arm=='retry-equipment':
        equipped=first('equipment-equipped');mutated=first('equipment-mutated',stamp(admission))
        restored=first('equipment-restored',stamp(commit))
        need(stamp(equipped)<stamp(admission)<stamp(mutated)<stamp(commit)<stamp(restored),'equipment mutation outside retry warmup')
        need(integer(equipped,'count')==integer(mutated,'count')==integer(restored,'count')>0 and
             integer(equipped,'value')==integer(mutated,'value')==integer(restored,'value') in range(1,30),'equipment candidate identity/slot changed')
        need(any(a<stamp(mutated)<b for a,b in barriers['retry-admitted']) and
             any(stamp(admission)<=a<=b<stamp(mutated) for a,b in barriers['before-equipment']) and
             any(stamp(mutated)<a<stamp(commit)<b for a,b in barriers['after-equipment']), 'equipment mutation/restoration barrier order wrong')
        warm=first('candidate-begin',stamp(admission))
        need(stamp(mutated)<stamp(warm),'equipment changed after candidate warmup began')
        api['check_equipment'](directory)
        gear=read(directory/'equipment.csv')
        for phase,event in (('equipped',equipped),('mutated',mutated),('restored',restored)):
            snapshot=[r for r in gear if r['phase']==phase]
            need(snapshot and max(stamp(r) for r in snapshot)<=stamp(event),'equipment event precedes actual snapshot')
            need(all(integer(r,'owned_serial')==integer(event,'count') for r in snapshot),'equipment event/snapshot identity mismatch')
        need(max(stamp(r) for r in gear if r['phase']=='mutated')<stamp(warm) and
             min(stamp(r) for r in gear if r['phase']=='restored')>stamp(commit),'equipment snapshots outside warmup/commit order')
    if arm in ('retry-fail-once','retry-fail-twice'):
        count=1 if arm=='retry-fail-once' else 2
        failures=selected('allocation-failed')
        need([integer(e,'count') for e in failures]==list(range(1,count+1)),'allocation failure ordinals wrong')
        native=read(nonempty(root,str(directory/'native-attachments.csv')))
        need(launch.get('native_fault')==f'color:{count}' and len(native)==count*2,'native allocation fault plan/coverage wrong')
        for i in range(count):
            armed,injected=native[2*i:2*i+2];failure=failures[i]
            need(armed['status']=='armed' and injected['status']=='injected' and
                 integer(armed,'kind')==integer(injected,'kind')==1 and
                 integer(armed,'attempt')==integer(injected,'attempt')==i+1 and
                 injected['callback_restored']=='true' and injected['device_lost']=='false' and
                 integer(injected,'native_injections')==integer(armed,'native_injections')+1 and
                 integer(armed,'timestamp_ticks')<integer(injected,'timestamp_ticks')<stamp(failure), 'native NULL/callback evidence not ordered before failed candidate')
            failed=[e for e in selected('candidate-allocation-failed') if integer(e,'count')==integer(failure,'value') and
                    integer(armed,'timestamp_ticks')<stamp(e)<integer(injected,'timestamp_ticks')]
            need(len(failed)==1,'allocation failure not linked to actual native candidate failure')
        if count==2:
            need(not admissions and not selected('candidate-committed',stamp(begin)), 'twice-failed allocation recovered unexpectedly')
            log=nonempty(root,str(directory/'client.log')).read_text()
            need('World renderer setup failed:' in log and 'exit code 0xDEAF' in log,'twice-failed native fatal setup evidence absent')
    # The captured interval must include the race, not only an unrelated opening screenshot.
    start=stamp(admission or begin)
    finish=stamp(first('retry-committed',start)) if selected('retry-committed',start) else times[-1]
    covered=[r for r in rows if start<=integer(r,'monotonic_ticks')<=finish]
    need(covered and all(r.get('capture_status') in ('captured','reused') for r in covered), 'retry race presentation capture coverage absent/exhausted')
    return dict(arm=arm,events=len(events),barriers=sum(map(len,barriers.values())))
