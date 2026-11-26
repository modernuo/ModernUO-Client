"""Require fresh replies and checker coverage within the new round-trip stages."""
import json
import re
import sys
from pathlib import Path

text = Path(sys.argv[1]).read_text(errors='replace')
blocks = re.split(r'\[ECS\] driver> ', text)[1:]
previous = None
pending = None
invocations = []
stage = 'original'
coverage = {key: [] for key in ('sparse', 'return')}
for block in blocks:
    command = block.splitlines()[0].strip()
    if command == 'shot roundtrip-dense-before':
        stage = 'depart'
    if stage == 'depart' and command == 'say [go 1495 1629':
        stage = 'sparse'
    if stage == 'sparse' and command == 'say [go 5156 2150':
        stage = 'return'
    if command == 'shot roundtrip-dense-return':
        stage = 'finished'
    if stage in coverage:
        coverage[stage].extend(line for line in block.splitlines() if '[legacy-chunk-item-check] switch=' in line)
    if command.startswith('say '):
        pending = dict(command=command[4:], stage=stage, replies=[])
        invocations.append(pending)
    if command.startswith('journal '):
        snapshot = [line.split('[ECS] journal ', 1)[1] for line in block.splitlines() if '[ECS] journal ' in line]
        if previous is not None:
            overlap = min(len(previous), len(snapshot))
            while overlap and previous[-overlap:] != snapshot[:overlap]:
                overlap -= 1
            if pending is not None:
                pending['replies'].extend(snapshot[overlap:])
        previous = snapshot
reports = []
for stage, command, reply in (
    ('sparse', '[global set hue 33 where Static Name = PhaseB-G1-Burst', 'Property has been set.'),
    ('sparse', '[set hue 44', 'Property has been set.'),
    ('sparse', '[delete', 'The item has been deleted.'),
    ('finished', '[delete', 'The item has been deleted.'),
):
    calls = [i for i in invocations if i['stage'] == stage and i['command'] == command]
    reports.append(dict(stage=stage, command=command, calls=calls,
                        passed=len(calls) == 1 and any(r.startswith('System:') and reply in r for r in calls[0]['replies'])))
# The switch field reports the requested setting, not admission. Require cumulative resident
# progress across the returned dense stage; sparse admission itself is checked by CPU integration.
def maximum(lines, key):
    return max((int(m.group(1)) for line in lines if (m := re.search(r'\b' + key + r'=(\d+)', line))), default=0)
progress = {key: maximum(coverage['return'], key) > maximum(coverage['sparse'], key)
            for key in ('served_items', 'compared')}
passed = all(r['passed'] for r in reports) and all(coverage.values()) and all(progress.values())
print(json.dumps(dict(mutations=reports, coverage=coverage, dense_reentry_progress=progress, passed=passed), indent=2))
raise SystemExit(0 if passed else 1)
