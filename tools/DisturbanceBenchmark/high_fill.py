"""Score high piles independently of the original calibration matrix."""
import sys
from pathlib import Path
from statistics import mean

from calibration import FIELDS, metrics

SWEEP = [f'm{i}' for i in range(75, 126, 5)]
RISES = (2, 4, 6, 8, 12, 16, 24, 32)


def read_tall(path):
    rows = {}
    for line in Path(path).read_text(encoding='utf-8-sig', errors='replace').splitlines():
        if not line.startswith('TallRow ') and '[ATD] TallRow ' not in line:
            continue
        parts = line.split('TallRow ', 1)[1].split()
        r = dict(zip(FIELDS, parts))
        identity = tuple(int(r[k]) for k in ('batch', 'site', 'rise'))
        if identity in rows:
            raise ValueError(f'Duplicate {identity}')
        for token in parts[len(FIELDS):]:
            key, *v = token.split(':')
            if key == 'profile':
                r[key] = float(v[1]) if int(v[0]) >= 3 else None
            else:
                r[key] = (int(v[0]), int(v[1]), int(v[2]), float(v[3]), int(v[4]))
        if not all(k in r for k in ['own', 'raw', *SWEEP]):
            raise ValueError(f'Incomplete predictors {identity}')
        rows[identity] = r
    return rows


def report(rows):
    expected = {(b, 1, h) for b in range(10, 20) for h in RISES}
    expected.update((b, 0, h) for b in (10, 15) for h in RISES[:4])
    if set(rows) != expected:
        raise ValueError(f'Unexpected or missing observations: {set(rows) ^ expected}')
    flat = [r for (b, s, h), r in rows.items() if s]
    if len({(r['x'], r['y'], r['ground']) for r in flat}) != 1:
        raise ValueError('Flat site changed')
    materials = ('SandDisrupted', 'Landfill', 'Dirt', 'RockDisrupted', 'Slag')
    for (batch, site, rise), row in rows.items():
        if row['material'] != materials[batch % 5] + '_Terrain':
            raise ValueError(f'Unexpected material in batch {batch}')
        if site and (int(row['reach']) >= 68 or int(row['wet']) or
                     (rise >= 12 and not row.get('profile'))):
            raise ValueError(f'Invalid plateau observation in batch {batch} at rise {rise}')
    print('Interior gradients by rise, mean over both runs')
    for mat in sorted({r['material'] for r in flat}):
        group = [r for r in flat if r['material'] == mat]
        slopes = [mean(r['profile'] for r in group if int(r['rise']) == h) for h in RISES[-4:]]
        mid = (float(group[0]['minimum']) + float(group[0]['maximum'])) / 2
        print(mat, 'midpoint', round(mid, 4), 'converted', round(mid*2/3, 4),
              '12/16/24/32', *(round(v, 4) for v in slopes))
        large = [r for r in group if int(r['rise']) >= 24]
        for k in dict.fromkeys(['m100', 'm95', 'm90', max(SWEEP, key=lambda k: metrics(large, k)[0])]):
            print(' ', k, *metrics(large, k))
    print('Group, slope, mean IoU %, predicted, raised, missed, recall %, max missed rise, predicted ocean')
    for label, group in [('small', [r for r in flat if int(r['rise']) <= 8]),
                         ('medium', [r for r in flat if int(r['rise']) in (12, 16)]),
                         ('high', [r for r in flat if int(r['rise']) >= 24]),
                         ('forward-high', [r for r in flat if int(r['rise']) >= 24 and int(r['batch']) < 15]),
                         ('reverse-high', [r for r in flat if int(r['rise']) >= 24 and int(r['batch']) >= 15]),
                         ('shore', [r for (b, s, h), r in rows.items() if not s])]:
        for k in ['own', 'raw', *SWEEP]:
            print(label, k, *metrics(group, k))


if __name__ == '__main__':
    report(read_tall(sys.argv[1]))
