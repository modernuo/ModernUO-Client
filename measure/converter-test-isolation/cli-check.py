"""Compare baseline/fixed CLI bytes and exit codes on a generated pack.
The general verifier also compares all diagnostic bytes after masking only its existing time/RSS telemetry.
Run from the repository root after a Release build. Generated data stays beside this script.
"""
from pathlib import Path
import hashlib
import json
import os
import re
import subprocess
import sys

root = Path(__file__).resolve().parent
source = root / 'synthetic-uo'
pack = root / 'synthetic-pack'
source.mkdir(exist_ok=True)
pack.mkdir(exist_ok=True)
(pack / 'unexpected.txt').unlink(missing_ok=True)
# Nonempty files are required by the memory-mapped MUL readers. All index entries are absent.
for name in ['art.mul', 'texmaps.mul', 'radarcol.mul']:
    (source / name).write_bytes(bytes(4))
for name in ['artidx.mul', 'texidx.mul']:
    (source / name).write_bytes(bytes([255]) * 8 + bytes(4))
(source / 'hues.mul').write_bytes(bytes(708))
(source / 'tiledata.mul').write_bytes(bytes(512 * (4 + 32 * 30) + (4 + 32 * 41)))
manifest = {'version': 1, 'facets': [], 'files': []}
(pack / 'manifest.json').write_text(json.dumps(manifest), encoding='utf-8')
env = os.environ.copy()
env['DOTNET_GCHeapHardLimit'] = '0x200000000'
base = root / 'base-cli' / 'Uo.Converter.dll'
variant = sys.argv[1] if len(sys.argv) > 1 else 'true'
assert variant in ('true', 'false')
fixed = Path('tools/Uo.Converter/bin/' + ('' if variant == 'true' else 'nodev/') + 'Release/net11.0/Uo.Converter.dll').resolve()
records = []

def run(binary, args, label):
    result = subprocess.run(['dotnet', str(binary), *args], capture_output=True, env=env, timeout=120)
    (root / (label + '-' + variant + '.stdout')).write_bytes(result.stdout)
    (root / (label + '-' + variant + '.stderr')).write_bytes(result.stderr)
    return result

def compare(name, args, expected, telemetry=False):
    before = run(base, args, name + '-base')
    after = run(fixed, args, name + '-fixed')
    assert before.returncode == after.returncode == expected, (name, before.returncode, after.returncode, before.stderr, after.stderr)
    def normalize(data):
        if not telemetry:
            return data
        data = re.sub(rb'\[\s*\d+\.\d+s\]', b'[TIME]', data)
        return re.sub(rb'process peak working set \d+ MiB', b'process peak working set RSS MiB', data)
    assert normalize(before.stdout) == normalize(after.stdout), name + ' stdout differs'
    assert normalize(before.stderr) == normalize(after.stderr), name + ' stderr differs'
    records.append({'case': name, 'exit': expected, 'comparison': 'telemetry masked' if telemetry else 'raw byte equality',
                    'stdout_sha256': hashlib.sha256(normalize(after.stdout)).hexdigest(),
                    'stderr_sha256': hashlib.sha256(normalize(after.stderr)).hexdigest()})

# Build once from the baseline; both binaries then read precisely the same synthetic pack.
build_args = ['--out', str(pack), '--only', 'render-items,render-statics,render-seasons']
assert run(base, build_args, 'synthetic-build').returncode == 0
compare('metadata-success', [*build_args, '--verify-only', '--threads', '2', '--facets', '0,2'], 0)
# Full Verify.Run exercises manifest Parallel.ForEach, Reset, error accounting and the exit-2 path.
compare('verification-success', ['--uo', str(source), '--out', str(pack), '--debug', str(root / 'synthetic-debug'),
                                '--verify-only', '--client-version', '7.0.9.0', '--only', 'loose', '--threads', '2'], 0, telemetry=True)
(pack / 'unexpected.txt').write_text('a synthetic manifest file', encoding='utf-8')
m = json.loads((pack / 'manifest.json').read_text())
m['files'].append({'path': 'unexpected.txt', 'size': 1, 'sha256': '0' * 64})
(pack / 'manifest.json').write_text(json.dumps(m), encoding='utf-8')
compare('verification-failure', ['--uo', str(source), '--out', str(pack), '--debug', str(root / 'synthetic-debug'),
                                '--verify-only', '--client-version', '7.0.9.0', '--only', 'loose', '--threads', '2'], 2, telemetry=True)
# A refused manifest is also byte-stable and retains the CLI's exit-1 contract.
m['bodies'] = {'policy': 2147483647}
(pack / 'manifest.json').write_text(json.dumps(m), encoding='utf-8')
compare('manifest-refusal', ['--out', str(pack), '--verify-only', '--only', 'loose'], 1)
(root / ('cli-comparison-' + variant + '.json')).write_text(json.dumps(records, indent=2) + '\n', encoding='utf-8')
print(json.dumps(records, indent=2))
