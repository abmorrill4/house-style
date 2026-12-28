"""Recall on the errors nobody planted against changes shown on correct text, from `grammar --split natural`.

  python natural.py BASE [VARIANT ...]     each a results variant folder (it holds r1, r2, r3)
  python natural.py --list RUN             also every natural error of the analysis part that RUN misses

Reads scores.jsonl, which holds counts only. VARIANT is paired with BASE by passage, with a 95% interval.
"""
import collections, glob, json, math, os, sys

# Errors per 1,000 words that real documentation holds, for the share of shown changes that are worth showing.
RATE = 3.5


def load(folder):
    """passage -> counts, each the mean over the runs"""
    total, n = {}, 0
    for path in glob.glob(os.path.join(folder, 'r*', 'scores.jsonl')):
        n += 1
        for r in map(json.loads, open(path, encoding='utf-8')):
            t = total.setdefault(r['Id'], collections.Counter())
            for k, v in r.items():
                if isinstance(v, int):
                    t[k] += v
    if not n:
        raise SystemExit('no runs in ' + folder)
    return {i: {k: v / n for k, v in t.items()} for i, t in total.items()}, n


def interval(d):
    mean = sum(d) / len(d)
    half = 1.96 * math.sqrt(sum((x - mean) ** 2 for x in d) / (len(d) - 1) * len(d))
    return sum(d), sum(d) - half, sum(d) + half


def main():
    args = sys.argv[1:]
    listing = args[0] == '--list'
    if listing:
        args = args[1:]
    base, _ = load(args[0])
    natural = [i for i, r in base.items() if r.get('Errors')]
    clean = [i for i, r in base.items() if r.get('Clean')]
    count = sum(base[i]['Errors'] for i in natural)
    words = sum(base[i]['Words'] for i in clean)
    print('%d natural errors in %d passages; %d passages with no error, %d words' % (count, len(natural), len(clean), words))
    for folder in args:
        new, n = load(folder)
        offered = sum(new[i].get('FixedOffered', 0) for i in natural) / count
        false = 1000 * sum(new[i].get('Shown', 0) for i in clean) / words
        right = RATE * offered
        print('%s (%d runs)' % (os.path.basename(folder), n))
        print('  offered %.1f%%  proposed %.1f%%  Change All %.1f%%  false per 1,000 words %.2f  worth showing %.0f%%' % (
            100 * offered, 100 * sum(new[i].get('Fixed', 0) for i in natural) / count,
            100 * sum(new[i].get('FixedChangeAll', 0) for i in natural) / count, false, 100 * right / (right + false)))
        if folder == args[0]:
            continue
        for name, key, ids, scale in (('offered', 'FixedOffered', natural, 100 / count), ('false', 'Shown', clean, 1000 / words)):
            d = [new[i].get(key, 0) - base[i].get(key, 0) for i in ids]
            now, low, high = interval(d)
            print('  %-8s %+.2f [%+.2f, %+.2f]%s' % (name, now * scale, low * scale, high * scale, '' if low > 0 or high < 0 else '  no difference'))
    if not listing:
        return
    path = sorted(glob.glob(os.path.join(args[0], 'r1', 'passages.jsonl')))[0]
    for row in map(json.loads, open(path, encoding='utf-8')):
        for m in row['missedAt']:
            a, w = m['start'], m['was']
            print('%s %-13s %-15s %s[%s]%s' % (row['id'], m['stage'], m['kind'], row['input'][max(0, a - 55):a], w, row['input'][a + len(w):a + len(w) + 35]))


if __name__ == '__main__':
    main()
