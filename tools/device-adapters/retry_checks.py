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
    barriers={};cancelled={}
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
        cancel=prefix.with_suffix(prefix.suffix+'.cancelled')
        if cancel.is_file():
            reason=cancel.read_text()
            need((arm=='retry-lower-tier' and stage=='retry-admitted' and reason=='fallback') or
                 (arm=='retry-resize' and stage=='candidate-ready' and reason=='resize'), 'unexpected pause cancellation')
            cancellation=selected(stage+'-cancelled')
            sequence=int(ready.name.rsplit('.',2)[1])
            need(any(integer(e,'count')==sequence and stamp(e)>=done for e in cancellation), 'pause cancellation event missing')
            cancelled[(stage,ticks)]=reason
        barriers.setdefault(stage,[]).append((ticks,done))
    required={'compatibility-ready'}
    if arm not in ('retry-deadline','retry-fail-twice'):required.add('retry-admitted')
    if arm in ('retry-resize','retry-no-previous','retry-fail-once'):required.add('candidate-ready')
    if arm=='retry-resize':required.add('before-resize')
    if arm=='retry-lower-tier':required.add('before-tier')
    if arm=='retry-equipment':required.update(('before-equipment','after-equipment'))
    if arm=='retry-fail-twice':required.clear()
    need(required<=barriers.keys(),'required pause ready/release/done evidence absent in '+arm)
    attempts={};last_generation=0;pending=None;committed_presentations={}
    for e in events:
        name=e['event']
        if name not in ('candidate-begin','candidate-rejected','candidate-committed','candidate-allocation-failed'):continue
        generation=integer(e,'count');size=geometry(e)
        need(generation>0 and generation>=last_generation,'candidate identity moved backwards')
        last_generation=generation
        if name=='candidate-begin':
            need(pending is None, 'new candidate began before previous attempt ended')
            pending=(generation,size)
            if generation in attempts:need(attempts[generation][1]==size,'candidate identity reused at different dimensions')
            attempts[generation]=(stamp(e),size)
        elif name!='candidate-allocation-failed':
            need(pending==(generation,size),'candidate result does not end the active attempt')
            pending=None
            need(generation in attempts and attempts[generation][0]<stamp(e) and attempts[generation][1]==size,
                 'candidate result has no matching begin/identity/size')
            if name=='candidate-committed':
                presented=[r for r in rows if integer(r,'monotonic_ticks')>=stamp(e)]
                need(presented,'candidate commit never presented')
                row=presented[0]
                need(integer(row,'candidate_generation')==generation and row['world_complete']=='1' and row['loading']=='0',
                     'first post-commit presentation does not show the committed candidate')
                need(row.get('capture_status') in ('captured','reused') and row.get('present') in ('1',1) and row.get('held') in ('0',0),
                     'committed candidate output was not captured/shown')
                committed_presentations[stamp(e)]=integer(row,'monotonic_ticks')
                need((integer(row,'candidate_width'),integer(row,'candidate_height'))==size and
                     (integer(row,'world_width'),integer(row,'world_height'))==size and
                     (integer(row,'light_width'),integer(row,'light_height'))==size and
                     integer(row,'world_generation')==integer(row,'light_generation')>0,'candidate commit presented stale light or wrong size')
    need(pending is None,'candidate attempt never ended')
    begin=first('compatibility-begin')
    for started in selected('retry-started'):
        need(integer(started,'value')==1500 and 0<=stamp(started)*1000/frequency-integer(started,'count')<=100 and
             any(0<stamp(started)-stamp(a)<=frequency/10 for a in selected('retry-admitted')),
             'retry start clock is not calibrated to its actual admission')
    if arm=='retry-deadline':
        need(not selected('retry-started') and not selected('retry-admitted'),'dedicated compatibility deadline unexpectedly admitted a GPU retry')
    for stage in selected('compatibility-begin'):

        need(0<=stamp(stage)*1000/frequency-integer(stage,'value')<=100,'compatibility start clock differs from event timestamp')
    for a,b in barriers.get('compatibility-ready',[]):
        stages=[e for e in selected('compatibility-begin') if stamp(e)<=a]
        need(stages,'compatibility barrier precedes compatibility admission')
        stage_start=stamp(stages[-1])
        earlier_commit=[e for e in selected('candidate-committed',stage_start) if stamp(e)<a]
        need(not earlier_commit,'compatibility barrier occurs after recovery')
        attempt=[e for e in selected('candidate-begin') if stamp(e)<=a]
        need(attempt and stamp(attempt[-1])>=stage_start,'compatibility-ready has no candidate attempt')
        candidate=attempt[-1]
        need(any(stamp(candidate)<stamp(e) and integer(e,'count')==integer(candidate,'count') and
                 stamp(e)>=b for e in selected('candidate-committed')+selected('candidate-rejected')),
             'compatibility barrier is unrelated to a completed candidate attempt')
    admissions=selected('retry-admitted')
    admission=admissions[0] if admissions else None
    if arm not in ('retry-deadline','retry-fail-twice'):
        need(admission is not None and stamp(begin)<stamp(admission),'retry admission missing or before fallback')
        need(integer(admission,'count')==960 and integer(admission,'value')==540,'admission dimensions differ from fixture')
        need(any(stamp(admission)<=a<=b for a,b in barriers['retry-admitted']),'admission pause predates actual admission')
        for a,b in barriers['retry-admitted']:
            episode=[e for e in admissions if stamp(e)<=a]
            need(episode,'admission pause has no admission')
            if ('retry-admitted',a) not in cancelled:
                need(not [e for e in selected('candidate-begin',stamp(episode[-1])) if stamp(e)<b], 'candidate warmup preceded admission release')
        for a,b in barriers.get('candidate-ready',[]):
            need(stamp(admission)<=a<b,'candidate pause outside retry episode')
            attempts_before=[e for e in selected('candidate-begin',stamp(admission)) if stamp(e)<=a]
            need(attempts_before,'candidate pause has no warmed candidate')
            warmed=attempts_before[-1]
            result=[e for e in selected('candidate-committed',b) if e['count']==warmed['count'] and e['value']==warmed['value']]
            need(('candidate-ready',a) in cancelled or result,'candidate pause is not linked to its completed warmup')
    for e in selected('no-previous'):
        need(integer(e,'count')==0,'no-previous arm retained a complete world')
    if arm=='retry-no-previous':
        removed=first('no-previous',stamp(admission))
        need(any(stamp(removed)<=integer(r,'monotonic_ticks') and r['loading']=='1' and
                 integer(r,'world_generation')==integer(r,'light_generation')==0 for r in rows),'no-previous removal not presented as loading')
    for e in selected('deadline-loading'):
        need(integer(e,'value')==1500 and integer(e,'count')>=1500,'deadline event elapsed/required payload invalid')
        starts=sorted(selected('compatibility-begin')+selected('retry-started'),key=stamp)
        starts=[event for event in starts if stamp(event)<stamp(e)]
        need(starts,'deadline has no stage start')
        stage=starts[-1];start_ms=integer(stage,'value' if stage['event']=='compatibility-begin' else 'count')
        elapsed=stamp(e)*1000/frequency-start_ms
        need(elapsed>=1500 and 0<=elapsed-integer(e,'count')<=100,'deadline payload disagrees with absolute elapsed clock')
    if arm=='retry-deadline':
        deadline=first('deadline-loading',stamp(begin))
        rejected=[e for e in selected('candidate-rejected',stamp(begin)) if stamp(e)<stamp(deadline)]
        need(rejected and not selected('candidate-committed',stamp(begin)), 'deadline arm committed incomplete content')
        need(any(stamp(begin)<=integer(r,'monotonic_ticks')<stamp(deadline) and r['loading']=='0' and r['world_complete']=='1'
                 for r in rows),'deadline did not retain the previous complete frame before expiry')
        loading=[r for r in rows if stamp(deadline)<=integer(r,'monotonic_ticks') and r['loading']=='1']
        need(loading and integer(loading[0],'monotonic_ticks')-stamp(deadline)<=frequency,
             'deadline loading not presented near actual expiry')
    if arm=='retry-resize':
        resize=first('resize-rejected',stamp(admission));old=integer(resize,'count')
        need((old>>32,old&0xffffffff)==(960,540) and dimensions(resize)==(1280,720),'resize rejection sizes wrong')
        old_candidates=[e for e in selected('candidate-begin',stamp(admission)) if stamp(e)<stamp(resize)]
        need(old_candidates and any(stamp(e)<stamp(resize) and e['count']==old_candidates[-1]['count'] and
                 e['value']==old_candidates[-1]['value'] for e in selected('candidate-rejected',stamp(old_candidates[-1]))),
             'old resize candidate was not warmed/rejected before resize')
        new=first('candidate-begin',stamp(resize))
        need(integer(new,'count')>integer(old_candidates[-1],'count') and geometry(new)==(1280,720),'resize reused old candidate identity/size')
        need(any(stamp(old_candidates[0])<=a<=b<=stamp(resize) for a,b in barriers['before-resize']), 'resize mutation not inside paused candidate race')
        need(any(a<=stamp(resize)<=b and cancelled.get(('candidate-ready',a))=='resize'
                 for a,b in barriers['candidate-ready']), 'old candidate pause was not explicitly cancelled by resize')
        need(any(stamp(new)<=a<b and ('candidate-ready',a) not in cancelled
                 for a,b in barriers['candidate-ready']), 'replacement candidate completed without its own pause')
    if arm=='retry-lower-tier':
        tier=first('lower-tier-rejected',stamp(admission))
        need(integer(tier,'count')==512<<20 and integer(tier,'value')==256<<20,'lower-tier rejection allowance payload wrong')
        need(not [e for e in selected('retry-committed',stamp(admission)) if stamp(e)<stamp(tier)],'lower tier changed after retry commit')
        first('compatibility-begin',stamp(tier))
        need(any(a<=stamp(tier)<=b and cancelled.get(('retry-admitted',a))=='fallback'
                 for a,b in barriers['retry-admitted']), 'lower tier did not explicitly cancel the old admission pause')
        need(any(a<=stamp(tier)<=b for a,b in barriers['retry-admitted']) and
             any(stamp(admission)<=a<=b<=stamp(tier) for a,b in barriers['before-tier']), 'tier mutation outside admission pause')
    if arm in ('retry-resize','retry-no-previous','retry-fail-once','retry-equipment'):
        commit=first('retry-committed',stamp(admission))
        matching=[e for e in selected('candidate-committed',stamp(admission)) if stamp(e)<stamp(commit) and
                  e['count']==commit['count'] and e['value']==commit['value']]
        need(matching,'retry commit not tied to completed candidate identity/size')
        need(committed_presentations[stamp(matching[-1])]>=stamp(commit), 'retry was presented before its commit event')
        if arm=='retry-resize':
            need(commit['count']==new['count'] and geometry(commit)==(1280,720),'resize committed a different candidate or size')
        if arm=='retry-no-previous':
            need(any(stamp(removed)<=integer(r,'monotonic_ticks')<stamp(commit) and r['loading']=='1' and
                     integer(r,'world_generation')==integer(r,'light_generation')==0 for r in rows), 'no-previous loading only occurred after recovery')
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
        equipment=api['check_equipment'](directory)
        need(equipment['fixture_slots']==[integer(mutated,'value')],'equipment event slot differs from actual mutated slot')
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
        for i,failure in enumerate(failures):
            next_outcome=stamp(failures[i+1]) if i+1<len(failures) else (stamp(first('candidate-committed',stamp(failure))) if count==1 else float('inf'))
            need(any(stamp(failure)<=integer(r,'monotonic_ticks')<next_outcome and r['loading']=='1' and r.get('capture_status') in ('captured','reused') for r in rows),
                 'native allocation failure has no loading presentation before recovery/next failure')
        if count==2:
            need(not admissions and not selected('candidate-committed',stamp(begin)), 'twice-failed allocation recovered unexpectedly')
            log=nonempty(root,str(directory/'client.log')).read_text()
            need('World renderer setup failed:' in log and 'exit code 0xDEAF' in log,'twice-failed native fatal setup evidence absent')
    # The captured interval must include the race, not only an unrelated opening screenshot.
    start=stamp(admission or begin)
    if arm=='retry-lower-tier':
        recovery=first('candidate-committed',stamp(first('compatibility-begin',stamp(tier))))
        finish=committed_presentations[stamp(recovery)]
    elif arm=='retry-fail-twice':finish=integer(rows[-1],'monotonic_ticks')
    elif selected('retry-committed',start):
        retry_commit=first('retry-committed',start)
        candidate=next(e for e in selected('candidate-committed',start) if e['count']==retry_commit['count'] and e['value']==retry_commit['value'])
        finish=committed_presentations[stamp(candidate)]
    elif arm=='retry-deadline':finish=integer(loading[0],'monotonic_ticks')
    else:finish=times[-1]
    for stage in selected('compatibility-begin'):
        recovery=selected('candidate-committed',stamp(stage))
        if recovery:
            stage_finish=committed_presentations[stamp(recovery[0])]
            interval=[r for r in rows if stamp(stage)<=integer(r,'monotonic_ticks')<=stage_finish]
            need(interval and all(r.get('capture_status') in ('captured','reused') for r in interval),
                 'compatibility allocation/recovery capture interval missing')
    covered=[r for r in rows if start<=integer(r,'monotonic_ticks')<=finish]
    need(covered and all(r.get('capture_status') in ('captured','reused') for r in covered), 'retry race presentation capture coverage absent/exhausted')
    return dict(arm=arm,events=len(events),barriers=sum(map(len,barriers.values())))
