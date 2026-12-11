"""Parse atd_fill_calibration log rows and evaluate held-out spread."""
import sys
from pathlib import Path
from statistics import mean

FIELDS = 'batch site x y ground material minimum maximum slope rise passes volume raised reach wet'.split()
KEYS = ['global', 'own'] + [f'x{i}' for i in range(10, 33)]


def read(path):
    seen = set()
    for line in Path(path).read_text(encoding='utf-8-sig', errors='replace').splitlines():
        if not line.startswith('CalRow ') and '[ATD] CalRow ' not in line:
            continue
        parts = line.split('CalRow ', 1)[1].split()
        row = dict(zip(FIELDS, parts))
        identity = tuple(int(row[k]) for k in ('batch', 'site', 'rise'))
        if identity in seen:
            raise ValueError(f'Duplicate {identity}')
        seen.add(identity)
        for token in parts[len(FIELDS):]:
            key, raw, count, miss, depth, ocean = token.split(':')
            row[key] = (int(raw), int(count), int(miss), float(depth), int(ocean))
        assert all(k in row for k in KEYS)
        assert row['own'] == row['x10']
        yield row
    expected = {(b, s, h) for b in range(8) for s in range(5) for h in (2, 4, 6, 8)
                if s or b >= 4 or h != 2}
    if seen != expected:
        raise ValueError(f'Unexpected or missing observations: {seen ^ expected}')


def metrics(rows, key):
    raised = predicted = missed = ocean = 0
    worst = 0
    scores = []
    for r in rows:
        _, p, m, d, w = r[key]
        a = int(r['raised'])
        assert 0 <= a - m <= p and w <= p
        raised += a
        predicted += p
        missed += m
        ocean += w
        worst = max(worst, d)
        scores.append((a-m)/(p+m) if p+m else 1)
    return (round(mean(scores)*100, 2), predicted, raised, missed, round(100*(1-missed/raised), 2), worst, ocean)


def best(rows):
    return max(KEYS[2:], key=lambda k: metrics(rows, k)[0])


def report(rows):
    print('case, slope, mean IoU %, predicted, raised, missed, recall %, max missed rise, predicted ocean')
    for mat in sorted({r['material'] for r in rows}):
        group = [r for r in rows if r['material'] == mat]
        train = [r for r in group if int(r['site']) and int(r['batch']) < 4]
        if not train:
            continue
        choice = best(train)
        cautious = max((k for k in KEYS[2:] if metrics(train, k)[4] >= 99),
                       key=lambda k: metrics(train, k)[0], default='global')
        for r in group:
            r['fit'] = r[choice]
            r['cautious'] = r[cautious]
        print(mat, 'fit', choice, 'slope', round(float(train[0]['slope'])*int(choice[1:])/10, 4))
        print('99% training recall', cautious)
        for name, subset in [('fit', train),
                             ('flat', [r for r in group if int(r['site']) and int(r['batch']) >= 4]),
                             ('shore', [r for r in group if not int(r['site'])])]:
            if subset:
                for key in dict.fromkeys(['global', 'own', choice, cautious]):
                    print(name, key, *metrics(subset, key))
    for label, subset in [('flat', [r for r in rows if int(r['site']) and int(r['batch']) >= 4]),
                          ('shore', [r for r in rows if not int(r['site'])]),
                          ('shore18', [r for r in rows if r['site'] == '0' and r['rise'] == '4'])]:
        for key in ('global', 'own', 'fit', 'cautious'):
            print('pooled', label, key, *metrics(subset, key))
    for r in rows:
        if int(r['site']) == 0:
            print('shore', r['batch'], r['material'], r['rise'], r['raised'], r['reach'], r['wet'],
                  r['global'][0], r['own'][0])


if __name__ == '__main__':
    data = list(read(sys.argv[1]))
    report(data)
