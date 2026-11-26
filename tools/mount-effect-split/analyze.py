"""Strict pose coverage and detector verdict; missing telemetry is a harness failure."""
import argparse
import csv
import json
import re
from pathlib import Path

COUNTERS = ('adjusted', 'conflict', 'clamp_blocked', 'split', 'crossings', 'parity')
FACINGS = dict(zip(('North','Right','East','Down','South','Left','West','Up'), range(8)))


def number(text):
    return int(text, 16) if text.lower().startswith('0x') else int(text)


def analyze(manifest, log):
    poses = {p['id']: p for p in manifest['poses']}
    results = {key: dict(p, checked=0, **{k: 0 for k in COUNTERS}) for key,p in poses.items()}
    active = None
    seen = set()
    ended = set()
    aggregate_ended = set()
    errors = []
    mounted = False
    for rejection in ('That is not a valid command', 'Usage: [BenchFx', 'Unknown command', 'runtime switch to gpu refused'):
        if rejection in log:
            errors.append(f'client/server command rejected: {rejection}')
    for line in log.splitlines():
        if re.search(r'\[order-check(?:-pose)?-error\]', line):
            errors.append('checker error: '+line)
        begin = re.search(r'driver> log POSE_BEGIN (\S+)', line)
        end = re.search(r'driver> log POSE_END (\S+)', line)
        if begin:
            if active is not None:
                errors.append(f'{active}: nested pose begin')
            active = begin[1]
            if active not in poses or active in seen:
                errors.append(f'unknown/duplicate pose {active}')
                active = None
                continue
            seen.add(active); mounted = False
        if end:
            if active != end[1]:
                errors.append(f'unmatched end {end[1]}')
            if active and not mounted:
                errors.append(f'{active}: actual mount not verified')
            if active and active not in aggregate_ended:
                errors.append(f'{active}: missing aggregate end')
            ended.add(end[1]); active = None
        if '[order-check-pose-end]' in line:
            fields = dict(re.findall(r'([a-z_]+)=([^\s,;]+)', line))
            try:
                pose_id = fields['pose']
                if active != pose_id or pose_id in aggregate_ended:
                    errors.append(f'unmatched/duplicate aggregate end {pose_id}')
                if number(fields['overflow']) != 0:
                    errors.append(f'{pose_id}: aggregate overflow')
                if number(fields.get('errors', '0')) != 0:
                    errors.append(f'{pose_id}: aggregate checker errors')
                aggregate_ended.add(pose_id)
            except (KeyError, ValueError) as exc:
                errors.append(f'malformed aggregate end: {exc}')
            continue
        is_aggregate = '[order-check-pose]' in line
        if is_aggregate and active is None:
            errors.append('aggregate outside active pose: '+line)
        if active is None:
            continue
        pose = poses[active]
        mount = re.search(r'mount item 0x([\da-fA-F]+) body (\d+)', line)
        if mount and (int(mount[1],16), int(mount[2])) == (pose['mount'],pose['body']):
            mounted = True
        # Ordinary logs are sampled and cannot prove the absence of frame failures.
        if not is_aggregate:
            continue
        fields = dict(re.findall(r'([a-z_]+)=([^\s,;]+)', line))
        try:
            if fields['pose'] != active or active in aggregate_ended:
                errors.append(f'{active}: unmatched/late aggregate {fields["pose"]}')
                continue
            if number(fields.get('error', '0')) != 0:
                errors.append(f'{active}: checker error')
            facing = FACINGS[fields['facing']] if fields['facing'] in FACINGS else number(fields['facing'])
            if (fields['renderer'].lower(), fields['switch'].lower(), number(fields['mount']),
                number(fields['body']), facing) != (pose['renderer'], str(pose['switch']).lower(),
                                                    pose['mount'],pose['body'],pose['facing']):
                errors.append(f'{active}: aggregate identity mismatch')
                continue
            # Require actual target-tile evidence, not another particle in BenchFx's ray.
            target = (number(fields['effect_x']),number(fields['effect_y'])) == (pose['effect_x'],pose['effect_y'])
            if number(fields['graphic']) != pose['graphic']:
                continue
            checked = number(fields['checked'])
            if checked < 0:
                raise ValueError('negative checked')
            if target:
                results[active]['checked'] += checked
            for name in COUNTERS:
                value = number(fields[name])
                if value < 0:
                    raise ValueError('negative counter')
                results[active][name] += value
        except (KeyError,ValueError) as exc:
            errors.append(f'{active}: malformed aggregate fields: {exc}')
    for key,pose in poses.items():
        row = results[key]
        if key not in seen or key not in ended or key not in aggregate_ended:
            errors.append(f'{key}: incomplete pose')
        if pose['position'] != 'off' and row['checked'] <= 0:
            errors.append(f'{key}: no target effect/mobile overlap checked')
        if row['parity'] or (pose['switch'] and (row['split'] or row['crossings'])):
            errors.append(f'{key}: detector failure')
    if 'driver> log MOUNT_SWEEP_CLEANUP_DONE' not in log:
        errors.append('missing cleanup marker: next scene preflight must repair shard')
    return list(results.values()), errors


def main():
    p = argparse.ArgumentParser()
    p.add_argument('directory', help='one arm directory, or job root containing arm directories')
    a = p.parse_args()
    root = Path(a.directory)
    manifests = sorted(root.rglob('manifest.json'))
    if not manifests:
        raise SystemExit('no manifests')
    rows = []; errors = []
    for path in manifests:
        log_path = path.parent/'client.log'
        if not log_path.exists():
            errors.append(f'{log_path}: missing log'); continue
        rr, ee = analyze(json.loads(path.read_text()), log_path.read_text(errors='replace'))
        rows.extend(rr); errors.extend(f'{path.parent.name}: {e}' for e in ee)
    with (root/'poses.csv').open('w', newline='') as f:
        writer = csv.DictWriter(f, fieldnames=list(rows[0]) if rows else ['id'])
        writer.writeheader(); writer.writerows(rows)
    flagged = [r['id'] for r in rows if any(r[k] for k in ('split','crossings','parity','clamp_blocked'))]
    (root/'flagged.json').write_text(json.dumps(flagged,indent=2)+'\n')
    groups = {}
    for row in rows:
        key = row['mount'],row['body'],row['renderer'],row['switch']
        totals = groups.setdefault(key,dict(poses=0,checked=0,**{k:0 for k in COUNTERS}))
        totals['poses'] += 1
        for k in ('checked',)+COUNTERS:
            totals[k] += row[k]
    lines = ['| Mount | Body | Renderer | Switch | Poses | Checked | Adjusted | Conflict | Clamp blocked | Split | Crossings | Parity |',
             '|---|---|---|---|---|---|---|---|---|---|---|---|']
    for (item,body,renderer,switch), totals in sorted(groups.items()):
        lines.append('| '+' | '.join(map(str,[f'0x{item:04X}',body,renderer,switch,*totals.values()]))+' |')
    lines += ['', 'PASS' if not errors else 'FAIL', *errors]
    (root/'report.md').write_text('\n'.join(lines)+'\n')
    print('\n'.join(lines))
    raise SystemExit(bool(errors))


if __name__ == '__main__':
    main()
