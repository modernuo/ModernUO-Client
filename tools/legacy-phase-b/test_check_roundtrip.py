import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

class RoundtripTests(unittest.TestCase):
    def run_log(self, missing=False, stale=False, progress=True):
        history = []
        lines = []
        def command(text):
            lines.append('[ECS] driver> ' + text)
        def journal():
            command('journal 100')
            lines.extend('[ECS] journal ' + line for line in history)
        def mutation(text, reply):
            command('say ' + text)
            if not missing:
                history.extend(['System: ' + reply, 'a llama: noise'])
            journal()
        def summary(n):
            lines.append(f'[legacy-chunk-item-check] switch=on frames=100 served_items={n} compared={n} stream_bad=0 order_bad=0 state_bad=0 light_bad=0 membership_bad=0')
        if stale:
            history.extend(['System: Property has been set.', 'System: The item has been deleted.'])
            missing = True
        journal()
        command('shot roundtrip-dense-before')
        command('say [go 1495 1629')
        summary(100)
        mutation('[global set hue 33 where Static Name = PhaseB-G1-Burst', 'Property has been set.')
        mutation('[set hue 44', 'Property has been set.')
        mutation('[delete', 'The item has been deleted.')
        command('say [go 5156 2150')
        summary(200 if progress else 100)
        command('shot roundtrip-dense-return')
        mutation('[delete', 'The item has been deleted.')
        with tempfile.TemporaryDirectory() as td:
            log = Path(td) / 'checker.log'
            log.write_text('\n'.join(lines))
            p = subprocess.run([sys.executable, '-I', str(Path(__file__).with_name('check_roundtrip.py')), str(log)], capture_output=True, text=True)
            return p.returncode, json.loads(p.stdout)

    def test_requires_fresh_mutations_and_dense_reentry_progress(self):
        rc, report = self.run_log()
        self.assertEqual(0, rc)
        self.assertTrue(report['passed'])

    def test_missing_mutation_replies_fail(self):
        self.assertEqual(1, self.run_log(missing=True)[0])

    def test_stale_replies_cannot_prove_mutations(self):
        self.assertEqual(1, self.run_log(stale=True)[0])

    def test_no_resident_progress_after_return_fails(self):
        self.assertEqual(1, self.run_log(progress=False)[0])

if __name__ == '__main__':
    unittest.main()
