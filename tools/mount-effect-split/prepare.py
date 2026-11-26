"""Generate bounded detector scenes from the production pack MountTable source."""
import argparse
import json
import re
from pathlib import Path

TAG = 'mount-effect-split-'
HUE = 1166
X, Y = 1227, 1724
FACINGS = ('North', 'Right', 'East', 'Down', 'South', 'Left', 'West', 'Up')
VECTORS = ((0,-1),(1,-1),(1,0),(1,1),(0,1),(-1,1),(-1,0),(-1,-1))
SAMPLES = {0x3ECE, 0x3ED3, 0x3EB4}  # large dragon, small capybara, tall unicorn


def mounts(source):
    text = Path(source).read_text(encoding='utf-8-sig')
    block = text.split('Entries =', 1)[1].split('];', 1)[0]
    rows = [dict(item=int(a,16), body=int(b,16), offset=int(c)) for a,b,c in
            re.findall(r'\(0x([0-9A-Fa-f]+),\s*0x([0-9A-Fa-f]+),\s*(-?\d+)\)', block)]
    if not rows or len({r['item'] for r in rows}) != len(rows):
        raise ValueError('empty or duplicate MountTable')
    return rows


def cleanup():
    return ['say [self set cantwalk false', 'say [BenchFx stop',
            'say [BenchFx champ clear', 'fx 0',
            f'say [global delete where horse Name starts {TAG}', 'wait 0.4', 'gumpok', 'wait 0.4',
            f'say [global delete where Item Name starts {TAG} Hue = {HUE}',
            'wait 0.4', 'gumpok', 'wait 0.4']


def scene(rows, renderer, enabled, dwell=1.0, shot_ids=(), only_flagged=False):
    lines = ['say [setsaves false', 'say [self res', 'wait 1'] + cleanup()
    lines += ['say [self set map Felucca', f'say [go {X} {Y} 1', 'wait 2',
              'winsize 1280x960', 'viewport 1280 960 0 0', 'zoom 1', 'mouse 1400 1100',
              'say [self set cantwalk true',
              f'say [TileXYZ {X} {Y} 1 1 0 Static 1295 set Name {TAG}floor Hue {HUE}',
              f'say [TileXYZ {X+1} {Y} 1 1 1 Static 1295 set Name {TAG}step Hue {HUE}',
              f'say [TileXYZ {X+1} {Y+1} 1 1 0 Static 128 set Name {TAG}wall Hue {HUE}',
              f'say [TileXYZ {X} {Y} 1 1 1 Gold set Name {TAG}gold Hue {HUE}',
              f'say [add horse set cantwalk true Name {TAG}mount', 'wait 0.5',
              'target ground 1 0', 'wait 0.6', 'use mobile 1 0', 'wait 1',
              'setting anim_freeze on', 'journal 30']
    poses = []
    for row in rows:
        item, body = row['item'], row['body']
        lines += [f'say [global set Body {body} ItemID {item} cantwalk true where horse Name = {TAG}mount',
                  'wait 0.5', f'say [set ItemID {item}', 'target worn 25', 'wait 0.5', 'mount']
        for facing, name in enumerate(FACINGS):
            lines += [f'say [self set Direction {name}', 'wait 0.3']
            dx, dy = VECTORS[facing]
            for position, (ox,oy) in [('off',(0,0)), ('own',(0,0)), ('front',(dx,dy)),
                                      ('behind',(-dx,-dy)), ('left',(dy,-dx)), ('right',(-dy,dx))]:
                key = f'{item:04X}-{renderer}-{int(enabled)}-{facing}-{position}'
                if only_flagged and key not in shot_ids:
                    continue
                pose = dict(id=key, mount=item, body=body, renderer=renderer,
                            switch=enabled, facing=facing, position=position,
                            effect_x=X+ox, effect_y=Y+oy, graphic=0x37CC)
                poses.append(pose)
                lines += ['say [BenchFx stop', 'fx 0', 'wait 0.5']
                if position != 'off':
                    # BenchFx's ray points north: its middle ray tile is origin.Y-5.
                    lines += [f'say [BenchFx rainbow {X+ox} {Y+oy+5}', 'wait 0.5']
                lines += [f'log POSE_BEGIN {key}', 'mount', f'ordercheck begin {key}', f'wait {dwell}']
                if key in shot_ids or (item in SAMPLES and position in ('off', 'own') and facing == 0):
                    lines += [f'shot {key}']
                lines += [f'ordercheck end {key}', f'log POSE_END {key}']
    lines += ['setting anim_freeze off'] + cleanup()
    lines += [f'say [go {X} {Y} 0', 'journal 20', 'log MOUNT_SWEEP_CLEANUP_DONE', 'quit']
    return lines, poses


def main():
    p = argparse.ArgumentParser()
    p.add_argument('--table', required=True)
    p.add_argument('--out', required=True)
    p.add_argument('--start', type=int, default=0)
    p.add_argument('--count', type=int, default=2)
    p.add_argument('--renderer', choices=('gpu','legacy'), required=True)
    p.add_argument('--switch', type=int, choices=(0,1), required=True)
    p.add_argument('--dwell', type=float, default=1.0)
    p.add_argument('--flagged', help='JSON list of pose ids from analyze.py')
    p.add_argument('--only-flagged', action='store_true', help='Investigate selected poses only')
    a = p.parse_args()
    if a.count < 1 or a.start < 0 or a.dwell < 0.5:
        p.error('count positive, start nonnegative, dwell >=0.5')
    all_rows = mounts(a.table)
    rows = all_rows[a.start:a.start+a.count]
    if not rows:
        p.error('empty shard')
    flagged = json.loads(Path(a.flagged).read_text()) if a.flagged else []
    lines, poses = scene(rows, a.renderer, bool(a.switch), a.dwell, flagged, a.only_flagged)
    out = Path(a.out); out.mkdir(parents=True, exist_ok=True)
    (out/'scene.txt').write_text('\n'.join(lines)+'\n')
    (out/'manifest.json').write_text(json.dumps(dict(mounts=rows, poses=poses, total_mounts=len(all_rows)), indent=2)+'\n')
    print(f'{len(rows)} mounts / {len(poses)} poses; table total {len(all_rows)}')


if __name__ == '__main__':
    main()
