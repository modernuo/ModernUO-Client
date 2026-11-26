"""Require fresh server deletion/count replies, with journal snapshots before each action."""
import json, re, sys
from pathlib import Path

def verify(root):
    root = Path(root)
    status_path = root / 'cleanup-items.status.json'
    status = json.loads(status_path.read_text()) if status_path.exists() else {}
    path = root / 'cleanup-items.log'
    text = path.read_text(errors='replace') if path.exists() else ''
    replies_by_action = {}
    previous = None
    action = None
    for block in re.split(r'\[ECS\] driver> ', text)[1:]:
        command = block.splitlines()[0].strip()
        if command.startswith('say '):
            action = command[4:]
        if not command.startswith('journal '):
            continue
        snapshot = [line.split('[ECS] journal ', 1)[1] for line in block.splitlines()
                    if '[ECS] journal ' in line]
        fresh = []
        if previous is not None:
            overlap = min(len(previous), len(snapshot))
            while overlap and previous[-overlap:] != snapshot[:overlap]:
                overlap -= 1
            fresh = snapshot[overlap:]
        previous = snapshot
        if action is not None:
            replies_by_action.setdefault(action, []).extend(fresh)
    reports = []
    for name in ('PhaseB-G1-Burst', 'PhaseB-G2-Mixed'):
        replies = {}
        for operation in ('delete', 'count'):
            prefix = f'[global {operation} where Static Name = {name}'
            replies[operation] = replies_by_action.get(prefix, [])
        deletion = any(r.startswith('System:') and re.search(r'The item has been deleted\.|Nothing was found to use this command on\.', r)
                       for r in replies['delete'])
        counts = [int(m.group(1)) for r in replies['count'] if r.startswith('System:')
                  and (m := re.search(r'There are (\d+) matching objects\.', r))]
        empty = bool(counts) and counts[-1] == 0
        reports.append(dict(name=name, server_replies=replies, deletion_reply=deletion,
                            zero_remaining=empty, passed=deletion and empty))
    errors = re.findall(r'.*(?:Unhandled|FATAL|Exception|unknown command|not a valid command|no target cursor|nothing to target|no such settings.json key).*',
                        text, re.I)
    resets = []
    for command, message, needed in (
        ('[BenchFx stop', 'BenchFx stopped.', 1),
        ('[BenchFx champ clear', 'tracked gold deleted.', 1),
        ('[self set cantwalk false', 'Property has been set.', 1),
        ('[self set map Felucca', 'Property has been set.', 1),
        ('[screen set cantwalk false where basecreature', 'Property has been set.', 3),
    ):
        count = sum(r.startswith('System:') and message in r for r in replies_by_action.get(command, []))
        resets.append(dict(command=command, fresh_replies=count, required=needed, passed=count >= needed))
    passed = (status.get('rc') == 0 and not status.get('timed_out', True) and not errors
              and all(r['passed'] for r in reports) and all(r['passed'] for r in resets))
    return dict(status=status, fixtures=reports, resets=resets, errors=errors, pass_cleanup=passed)

if __name__ == '__main__':
    result = verify(sys.argv[1])
    print(json.dumps(result, indent=2))
    sys.exit(0 if result['pass_cleanup'] else 1)
