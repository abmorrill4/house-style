"""Scores only the errors nobody planted (tests/grammar/natural.json), from runs of `grammar --split natural`.

  python natural.py RUN                    what RUN fixes of them, and the stage that loses each miss
  python natural.py BASE VARIANT [...]     each VARIANT against BASE, paired by passage, with a 95% interval
  python natural.py --list RUN             every natural error of the analysis part that RUN misses

RUN is a run's --out folder; its r2 and r3 are averaged in. Sealed passages are only ever counted.
"""
import collections, html, json, math, os, re, sys

MARK = re.compile(r'\[\[([a-z-]+)\|(.*?)\|(.*?)\]\]', re.S)
DATA = os.path.join(os.path.dirname(__file__), '..', '..', 'tests', 'grammar')


def errors():
    ids = json.load(open(os.path.join(DATA, 'natural.json'), encoding='utf-8'))
    found = {}
    for part in ('analysis', 'sealed'):
        for line in open(os.path.join(DATA, 'passages-%s.jsonl' % part), encoding='utf-8'):
            p = json.loads(line)
            if p['id'] not in ids:
                continue
            marks, text, at = [], '', 0
            for m in MARK.finditer(p['text']):
                text += p['text'][at:m.start()]
                start = len(html.unescape(re.sub(r'<[^>]*>', '', text)))
                marks.append((m[1], start, m[2], m[3].split('~')))
                text += m[2]
                at = m.end()
            whole = html.unescape(re.sub(r'<[^>]*>', '', MARK.sub(lambda m: m[2], p['text'])))
            found[p['id']] = dict(part=part, element=p['element'], text=whole, errors=[marks[i] for i in ids[p['id']]])
    return found


def runs(folder):
    for sub in ('', 'r2', 'r3'):
        path = os.path.join(folder, sub, 'passages.jsonl')
        if os.path.exists(path):
            yield {r['id']: r for r in map(json.loads, open(path, encoding='utf-8'))}


def stage(row, error):
    """fixed (in Change All), or the stage that lost it."""
    for m in row['missedAt']:
        if m['kind'] == error[0] and abs(m['start'] - error[1]) <= 1:
            return m['stage']
    return 'fixed'


def score(folder, truth):
    """passage -> [offered, proposed, change all], each the mean count over the runs"""
    total = collections.defaultdict(lambda: [0.0, 0.0, 0.0])
    n = 0
    for run in runs(folder):
        n += 1
        for i, p in truth.items():
            row = run[i]
            if row.get('error'):
                raise SystemExit('failed passage %s in %s' % (i, folder))
            missed = collections.Counter(x.split()[0] + '@' + x.rsplit('@', 1)[1] for x in row['missed'])
            for e in p['errors']:
                s = stage(row, e)
                total[i][0] += s in ('fixed', 'held')
                total[i][1] += not any(missed['%s@%d' % (e[0], e[1] + d)] for d in (0, -1, 1))
                total[i][2] += s == 'fixed'
    return {i: [v / n for v in total[i]] for i in truth}, n


def main():
    truth = errors()
    args = sys.argv[1:]
    listing = args[0] == '--list'
    if listing:
        args = args[1:]
    count = sum(len(p['errors']) for p in truth.values())
    base, n = score(args[0], truth)
    print('%d natural errors in %d passages, %s: offered %.1f%%, proposed %.1f%%, Change All %.1f%% (%d runs)' % (
        (count, len(truth), os.path.basename(args[0])) + tuple(100 * sum(v[k] for v in base.values()) / count for k in range(3)) + (n,)))
    for other in args[1:]:
        new, n = score(other, truth)
        for k, name in enumerate(('offered', 'proposed', 'Change All')):
            d = [new[i][k] - base[i][k] for i in truth]
            mean = sum(d) / len(d)
            half = 1.96 * math.sqrt(sum((x - mean) ** 2 for x in d) / (len(d) - 1) * len(d))
            print('  %-10s %-60s %+.1f points [%+.1f, %+.1f]' % (name, os.path.basename(other)[-60:], 100 * sum(d) / count,
                  100 * (sum(d) - half) / count, 100 * (sum(d) + half) / count))
    if len(args) > 1:
        return
    stages, kinds, first = collections.Counter(), collections.defaultdict(collections.Counter), next(runs(args[0]))
    for run in runs(args[0]):
        for i, p in truth.items():
            for e in p['errors']:
                s = stage(run[i], e)
                stages[s] += 1.0 / n
                kinds[s][e[0]] += 1.0 / n
    print('stages: ' + ', '.join('%s %.1f' % x for x in stages.most_common()))
    for s, c in kinds.items():
        if s != 'fixed':
            print('  %s: %s' % (s, ', '.join('%s %.1f' % x for x in c.most_common(9))))
    print('by element, share offered: ' + ', '.join('%s %.0f%% of %d' % (t, 100 * sum(base[i][0] for i in truth if truth[i]['element'] == t) / k, k)
          for t, k in collections.Counter(p['element'] for p in truth.values() for _ in p['errors']).most_common()))
    if not listing:
        return
    for i, p in truth.items():
        if p['part'] != 'analysis':
            continue
        for e in p['errors']:
            s = stage(first[i], e)
            if s != 'fixed':
                a, w = e[1], e[2]
                print('%s %s %-13s %-15s %s[%s -> %s]%s' % (i, p['element'], s, e[0], p['text'][max(0, a - 55):a].replace('\n', ' '),
                      w, e[3][0], p['text'][a + len(w):a + len(w) + 35].replace('\n', ' ')))


if __name__ == '__main__':
    main()
