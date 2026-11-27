"""Normal gameplay allocation/timing plans; never freeze animations."""
import argparse


def cleanup():
    return ['say:[self set cantwalk false', 'say:[BenchFx stop', 'say:[BenchFx champ clear',
            'effects:0', 'say:[global delete where horse Name starts mount-effect-split-', 'gumpok',
            'say:[global delete where Item Name starts mount-effect-split- Hue = 1166', 'gumpok']


def plan(renderer):
    entries = ['say:[setsaves false', 'say:[self res'] + cleanup()
    entries += ['say:[self set map Felucca', 'say:[go 5156 2150',
                'say:[range 40 set cantwalk false where basecreature', 'vsync:off']
    entries += [f'{renderer}.large:5156 2150:1', 'say:[go 1495 1629'] + cleanup()
    entries += [f'{renderer}.britain:1495 1629:1', 'say:[BenchFx rainbow 1495 1634',
                f'{renderer}.effects:1495 1629:1'] + cleanup()
    entries += ['say:[go 1495 1629']
    return ';'.join(entries)


if __name__ == '__main__':
    p = argparse.ArgumentParser(); p.add_argument('renderer', choices=('gpu','legacy'))
    print(plan(p.parse_args().renderer))
