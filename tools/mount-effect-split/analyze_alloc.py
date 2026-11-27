"""Allocation-only ABBA report. CPU timings remain unqualified on a busy machine."""
import collections
import json
import statistics
import sys
from pathlib import Path


def report(rows):
    runs = collections.defaultdict(lambda: collections.defaultdict(list))
    for row in rows:
        if row.get('anim_freeze'):
            raise ValueError('animation freeze invalidates gameplay measurement')
        runs[row['run']][row['tag']].append(row)
    renderers = {run.split('-')[0] for run in runs}
    if not renderers or not renderers <= {'gpu','legacy'}:
        raise ValueError('missing/unknown renderer')
    groups = collections.defaultdict(list)
    for renderer in sorted(renderers):
        for switch in ('false','true'):
            for slot,arm in enumerate(('base','new','new','base'),1):
                name = f'{renderer}-{switch}-{slot}-{arm}'
                if set(runs[name]) != {f'{renderer}.{s}' for s in ('large','britain','effects')}:
                    raise ValueError(f'{name}: missing scenes')
                for tag, windows in runs[name].items():
                    if len(windows) != 2:
                        raise ValueError(f'{name}/{tag}: expected two windows')
                    row = windows[1]
                    if any(k not in row for k in ('alloc_per_frame','gc0','gc1','gc2')):
                        raise ValueError('missing allocation/GC fields')
                    groups[renderer,switch,arm,tag].append(row)
    lines = ['Allocation-only, pinned ABBA; first travel/warmup window discarded. Timings are PARKED.',
             '', '| Renderer | Switch | Arm | Scene | B/frame median | GC 0/1/2 |',
             '|---|---|---|---|---|---|']
    for key, windows in sorted(groups.items()):
        values = [statistics.median(w['alloc_per_frame'] for w in windows),
                  '/'.join(str(sum(w[k] for w in windows)) for k in ('gc0','gc1','gc2'))]
        lines.append('| '+' | '.join(map(str,[*key,*values]))+' |')
    lines += ['', 'Branch minus base allocation medians (bytes/frame):']
    for renderer,switch,arm,tag in sorted(groups):
        if arm != 'new': continue
        new = statistics.median(w['alloc_per_frame'] for w in groups[renderer,switch,'new',tag])
        base = statistics.median(w['alloc_per_frame'] for w in groups[renderer,switch,'base',tag])
        lines.append(f'{renderer} switch={switch} {tag}: {new-base:+g}')
    return '\n'.join(lines)+'\n'


if __name__ == '__main__':
    path = Path(sys.argv[1])
    text = report([json.loads(line) for line in path.read_text().splitlines() if line.strip()])
    path.with_name('allocations.md').write_text(text)
    print(text)
