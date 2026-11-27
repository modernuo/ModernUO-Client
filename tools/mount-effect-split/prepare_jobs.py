"""Write reviewable per-shard submission wrappers; never submits or runs clients."""
import argparse
import importlib.util
from pathlib import Path

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location('mount_prepare', HERE/'prepare.py')
module = importlib.util.module_from_spec(spec); spec.loader.exec_module(module)
p = argparse.ArgumentParser()
p.add_argument('--table', default=str(HERE.parent.parent/'src/Uo.Pack/MountTable.cs'))
p.add_argument('--out', required=True)
a = p.parse_args()
out = Path(a.out); out.mkdir(parents=True,exist_ok=True)
rows = module.mounts(a.table)
commands = []
for start in range(0,len(rows),2):
    name = f'job-sweep-{start:03d}.sh'
    text = '\n'.join(['#!/usr/bin/env bash','exec >>"$JOB_DIR/out.log" 2>&1',
                      f'export MOUNT_START={start} MOUNT_COUNT=2',
                      'source "$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/job-sweep.sh"',''])
    (out/name).write_text(text)
    commands.append(f'rf-agent job submit --resource bench --owner mount-effect-split --name mount-sweep-{start:03d} --timeout 1200 --script "{(out/name).as_posix()}"')
for renderer in ('gpu','legacy'):
    name = f'job-alloc-{renderer}.sh'
    (out/name).write_text('\n'.join(['#!/usr/bin/env bash','exec >>"$JOB_DIR/out.log" 2>&1',
                                   f'export MOUNT_RENDERER={renderer}',
                                   'source "$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/job-alloc.sh"','']))
    commands.append(f'rf-agent job submit --resource bench --owner mount-effect-split --name mount-alloc-{renderer} --timeout 1200 --script "{(out/name).as_posix()}"')
(out/'submit-commands.txt').write_text('\n'.join(commands)+'\n')
print(f'{len(rows)} mounts, {len(commands)-2} bounded sweep jobs, two allocation jobs. No submissions made.')
