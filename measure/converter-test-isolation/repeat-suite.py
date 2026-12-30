"""Build both MuocDevTools variants, then run each converter suite 20 times, sequentially with xUnit defaults."""
from pathlib import Path
import json
import os
import subprocess
import time
import xml.etree.ElementTree as ET

out = Path(__file__).resolve().parent
env = os.environ.copy()
env['DOTNET_GCHeapHardLimit'] = '0x200000000'
project = 'tests/Uo.Converter.Tests'
results = []
for variant in ['true', 'false']:
    command = ['dotnet', 'build', project, '-c', 'Release', '-p:MuocDevTools=' + variant]
    with (out / ('build-' + variant + '.log')).open('wb') as log:
        subprocess.run(command, env=env, stdout=log, stderr=subprocess.STDOUT, timeout=300, check=True)
    print('Built MuocDevTools=' + variant, flush=True)
for iteration in range(1, 21):
    for variant in ['true', 'false']:
        name = f'{variant}-{iteration:02}'
        command = ['dotnet', 'test', project, '-c', 'Release', '-p:MuocDevTools=' + variant,
                   '--no-build', '--no-restore', '--logger', 'trx;LogFileName=' + name + '.trx',
                   '--results-directory', str(out)]
        print('Starting ' + name, flush=True)
        start = time.monotonic()
        with (out / (name + '.log')).open('wb') as log:
            process = subprocess.run(command, env=env, stdout=log, stderr=subprocess.STDOUT, timeout=900)
        tree = ET.parse(out / (name + '.trx'))
        counts = tree.find('.//{*}Counters').attrib
        record = {'variant': variant, 'iteration': iteration, 'exit': process.returncode,
                  'wall_seconds': round(time.monotonic() - start, 2), 'counts': counts}
        results.append(record)
        (out / 'repeat-summary.json').write_text(json.dumps(results, indent=2) + '\n', encoding='utf-8')
        print(json.dumps(record), flush=True)
        if process.returncode or int(counts['failed']):
            raise SystemExit('Converter suite failed; stopping at ' + name)
print('PASS: 20 complete suite runs in each variant', flush=True)
