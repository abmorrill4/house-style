"""Measures the convert prompt and the rules file importer. See README.md.
  kit.py gen    --set dev|heldout   ask the models (needs keys)
  kit.py score  --set dev|heldout   build the scorer and score the cached replies
  kit.py spot   --n 30              sample of the judge's decisions to check by hand
  kit.py spend
"""
import argparse, concurrent.futures as cf, hashlib, json, os, random, re, statistics, subprocess, sys, threading, time, urllib.request
HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
P = lambda *a: os.path.join(HERE, *a)
MODELS = {'luna': ('openai/gpt-6-luna', 'CONVERT_LUNA_KEY', 'max_completion_tokens', 0.10, 0.50),
          'sonnet': ('anthropic/claude-sonnet-5-5', 'CONVERT_CLAUDE_KEY', 'max_tokens', 2.0, 10.0),
          'haiku': ('anthropic/claude-haiku-5-5', 'CONVERT_CLAUDE_KEY', 'max_tokens', 0.10, 0.50)}
CAP = int(os.environ.get("CONVERT_CAP", 32000))
read = lambda p: open(p, encoding='utf-8-sig').read()
sha = lambda s: hashlib.sha256(s.encode('utf-8')).hexdigest()[:12]
_slots, _lock = [], threading.Lock()

def throttle(model):
    if model != 'luna': return
    while True:
        with _lock:
            now = time.time()
            _slots[:] = [t for t in _slots if now - t < 60]
            if len(_slots) < 25:
                _slots.append(now); return
        time.sleep(1)

def call(model, message):
    mid, env, capname, _, _ = MODELS[model]
    body = {'model': mid, capname: CAP, 'stream': True, 'stream_options': {'include_usage': True},
            'messages': message if isinstance(message, list) else [{'role': 'user', 'content': message}]}
    if EFFORT and model == 'luna': body['reasoning_effort'] = EFFORT
    last = None
    for attempt in range(3):
        throttle(model)
        req = urllib.request.Request(os.environ['CONVERT_GATEWAY'].rstrip('/') + '/v1/chat/completions', json.dumps(body).encode(),
              {'x-bf-vk': os.environ[env], 'Content-Type': 'application/json', 'User-Agent': 'prompt-kit'})
        t, text, usage, finish = time.time(), [], {}, None
        try:
            with urllib.request.urlopen(req, timeout=600) as r:
                for line in r:
                    line = line.decode('utf-8').strip()
                    if not line.startswith('data:') or line == 'data: [DONE]': continue
                    o = json.loads(line[5:])
                    if o.get('error'): raise RuntimeError('stream error')
                    if o.get('usage'): usage = o['usage']
                    for c in o.get('choices') or []:
                        text.append((c.get('delta') or {}).get('content') or '')
                        finish = c.get('finish_reason') or finish
            if not finish: raise RuntimeError('stream cut off')
            return ''.join(text), {'model': model, 'finish': finish, 'secs': round(time.time() - t), 'usage': usage}
        except Exception as e:
            last = '%s %s' % (type(e).__name__, getattr(e, 'code', ''))
            time.sleep(10 * (attempt + 1))
    raise RuntimeError(last)

USED = set()
EFFORT = None  # --effort: the model's reasoning effort, and part of the cached reply's name

def cached(model, message, folder, name):
    d = P('cache', folder); os.makedirs(d, exist_ok=True)
    base = os.path.join(d, name)
    USED.add(base)
    if not os.path.exists(base + '.json'):
        text, meta = call(model, message)
        open(base + '.md', 'w', encoding='utf-8', newline='').write(text)
        json.dump(meta, open(base + '.json', 'w'))
    return base + '.md'

def guides(which):
    s = json.load(open(P('split.json')))
    return s[which]

def runs(a):
    prompt = read(a.prompt)
    for m in a.models.split(','):
        for g in guides(a.set):
            guide = read(P('guides', g + '.md'))
            message = prompt + '\n\n--- Attached: style guide ---\n' + guide
            for n in range(1, a.runs + 1):
                yield m, g, n, message, '%s.%s.%s.run%d' % (g, sha(prompt), sha(guide), n) + ('.' + EFFORT if EFFORT and m == 'luna' else '')

def gen(a):
    def one(j):
        m, g, n, message, name = j
        try: cached(m, message, m, name); return None
        except Exception as e: return '%s %s run %d failed: %s' % (m, g, n, e)
    with cf.ThreadPoolExecutor(5) as ex:
        bad = [r for r in ex.map(one, runs(a)) if r]
    print('\n'.join(bad) or 'all replies present')

def gold(g):
    rules = []
    for line in read(P('gold', g + '.txt')).splitlines():
        if not line.strip(): continue
        f = (line.split('|') + [''] * 6)[:6]
        kind, gid, statement, flag, ok, fix = f
        sent = lambda s: [x.strip() for x in s.split(' ; ') if x.strip()]
        flags = []
        for s in (sent(flag) if kind != 'G' else []):
            i = s.index('[['); j = s.index(']]')
            flags.append((s[:i] + s[i+2:j] + s[j+2:], i, j - i - 2))
        oks = sent(ok)
        # A guideline has one optional column of sentences, the ones that must stay unflagged.
        if kind == 'G': oks = sent(flag) + oks
        rules.append({'kind': kind, 'id': gid, 'statement': statement, 'flags': flags, 'oks': oks, 'fix': fix.strip()})
    return rules

def must_not(rules):
    """The generic sentences for one guide: those that don't hold its own wrong text, as written."""
    wrong = {f[0][f[1]:f[1] + f[2]].strip() for r in rules for f in r['flags']}
    def held(w, line):
        # A banned word is banned with a sentence's capital too. A name with more capitals counts only as written.
        ordinary = w[1:] == w[1:].lower()
        return re.search(r'(?<!\w)%s(?!\w)' % re.escape(w), line, re.I if ordinary else 0)
    wrong = [w for w in wrong if re.search(r'\w', w)]
    lines = [x.strip() for x in read(P('gold', 'must-not.txt')).splitlines()]
    return [x for x in lines if x and not x.startswith('#') and not any(held(w, x) for w in wrong)]

def table(reply):
    """The reply's rows by line number, split as the importer splits them."""
    rows, width = {}, None
    for n, line in enumerate(read(reply).split('\n'), 1):
        t = line.strip()
        if '|' not in t or re.match(r'^\|?[\s:|-]+\|?$', t): continue
        cells = [c.strip().replace('\\|', '|') for c in re.split(r'(?<!\\)\|', t.strip('|'))]
        if width is None:
            if cells[0].lower().strip('* ') == 'type': width = len(cells)
            continue
        c = cells + [''] * 9
        rows[n] = {'type': c[0].lower(), 'avoid': c[1], 'write': c[2], 'guideline': c[3], 'source': cells[-1], 'extra': len(cells) > width}
    return rows

JUDGE = """Match the rows of a converted rules table to the rules of a style guide.

RULES (id: what the guide states)
%s

ROWS (number | type | don't write | write instead | guideline | source sentence)
%s

For every row, answer with one line: number;ids;intact
- ids: the ids of the rules this row carries, separated by commas, or none. A row carries a rule when it is an attempt to express that rule, even a wrong or partial one.
- intact: judge all the rows that carry the same rule together, because a writer gets all of them. yes if, read together, they would make a writer follow that rule correctly, including its exceptions and where it applies. A rule split over two rows that together say all of it is yes on both. no if part of the rule or an exception is missing, or a row changes or reverses it. For a Word, Term or Pattern row judge the words to avoid and the replacement.
Answer with those lines only, one per row."""

def judge(g, rules, reply):
    rows = table(reply)
    if not rows: return {}
    msg = JUDGE % ('\n'.join('%s: %s' % (r['id'], r['statement']) for r in rules),
                   '\n'.join('%d | %s | %s | %s | %s | %s' % (n, x['type'], x['avoid'], x['write'], x['guideline'], x['source'][:200]) for n, x in rows.items()))
    name = '%s.%s' % (g, sha(msg))
    for attempt in range(3):
        res = verdicts(read(cached('haiku', msg, 'judge', name)), rules, rows)
        if len(res) >= 0.9 * len(rows): break
        # The judge stopped early or answered badly. Drop the answer and ask again.
        os.replace(P('cache', 'judge', name + '.json'), P('cache', 'judge', name + '.bad%d' % attempt))
        os.remove(P('cache', 'judge', name + '.md'))
    return res

def verdicts(out, rules, rows):
    ids = {r['id'] for r in rules}; res = {}
    for line in out.splitlines():
        m = re.match(r'\W*(\d+)\s*;\s*([^;]*);\s*(\w+)', line.strip())
        if m and int(m.group(1)) in rows:
            # The judge sometimes drops the letter: "3;1;yes" for "3;d1;yes".
            said = [i.strip() for i in m.group(2).split(',')]
            said = [rules[0]['id'][0] + i if i.isdigit() else i for i in said]
            res[int(m.group(1))] = ([i for i in said if i in ids], m.group(3).lower() == 'yes')
    return res

def blame(rule, flag_i, ok_i, sentences, hits, misrules):
    """True when a misfire is this rule's: the imported rule that catches it also flags correct text somewhere, or
    its own correct sentence is flagged on words the rule is about."""
    marked = []
    for k, i in enumerate(flag_i):
        _, start, length = rule['flags'][k]
        marked.append(sentences[i][start:start + length].lower())
        if any(h['imported'] and h['rule'] in misrules and h['start'] < start + length and start < h['start'] + h['len'] for h in hits.get(i, [])):
            return True
    for i in ok_i:
        for h in hits.get(i, []):
            if not h['imported']: continue
            found = sentences[i][h['start']:h['start'] + h['len']].lower().strip()
            if rule['kind'] == 'G':
                if found and found in rule['statement'].lower(): return True
            elif any(found and (found in x or x in found) for x in marked): return True
    return False

MEANING = """Each case names a rule from the style guide below and gives the guidelines an AI wrote to carry it. A writer sees all of a case's guidelines together and never sees the guide.

The rule line is only a short summary. The guide's own words decide what the rule asks, where it applies and what it excepts.

Answer yes when a writer following the guidelines would write what the guide asks. Different words, a different order, a split over several guidelines, a left-out example and reasonable shortening are all fine.
Answer no only when the difference would change what a writer actually writes in ordinary work: a requirement or exception the guide states is missing, a guideline says something different from the guide, or two guidelines contradict each other. Do not argue from unlikely edge cases.

THE STYLE GUIDE
<<<
%s
>>>

CASES
%s

Answer with one line per case and nothing else: number;yes or number;no;the missing or wrong part"""

def meaning(g, rules, rows, verdict):
    """Guideline rule id -> whether the guideline rows mapped to it carry its meaning, judged together."""
    cases = []
    for r in rules:
        if r['kind'] != 'G': continue
        mine = [rows[n]['guideline'] for n, (ids, _) in verdict.items() if r['id'] in ids and rows[n]['type'].startswith('guideline')]
        if mine: cases.append((r, mine))
    if not cases: return {}
    guide = read(P('guides', g + '.md'))
    msg = MEANING % (guide, '\n\n'.join('CASE %d\nRule: %s\nGuidelines:\n%s' % (i, r['statement'], '\n'.join('- ' + x for x in mine)) for i, (r, mine) in enumerate(cases, 1)))
    out = read(cached('haiku', msg, 'judge', '%s.meaning.%s' % (g, sha(msg))))
    res = {}
    for line in out.splitlines():
        m = re.match(r'\W*(?:CASE\s*)?(\d+)\s*;\s*(yes|no)', line.strip(), re.I)
        if m and 0 < int(m.group(1)) <= len(cases): res[cases[int(m.group(1)) - 1][0]['id']] = m.group(2).lower() == 'yes'
    return res

def right_use(use, fix, sentence, start):
    """The suggestion is the gold's replacement, capitals and all. A word that starts a sentence may take a capital."""
    use = use.strip()
    if use == fix: return True
    before = sentence[:start].rstrip()
    return (not before or before[-1] in '.!?') and use == fix[:1].upper() + fix[1:]

def classify(rule, rows, verdict, carried, kept, doubted, notes, hits, idx):
    """usable, misfire or lost, with the cause when it isn't usable."""
    flag_i, ok_i, _ = idx
    mine = [n for n, (ids, _) in verdict.items() if rule['id'] in ids]
    misfire = idx[2]
    note = lambda n: ' '.join(x for x in notes if re.match(r'Line %d\b' % n, x))
    def skipped():
        for n in mine:
            if n in doubted: return 'held back with a warning for the writer to decide'
            t = note(n)
            if 'was skipped' not in t: continue
            if 'repeats' in t or "already in the list" in t: return 'importer merged it into another rule'
            if 'already flag' in t or 'already has' in t: return 'left out as already in the guide, but different'
            if rows[n]['extra']: return 'bad pattern: unescaped pipe'
            if 'pattern' in t.lower(): return 'bad pattern: invalid'
            return 'importer rejected the row'
        return None
    if rule['kind'] == 'G':
        good = [n for n in mine if rows[n]['type'].startswith('guideline') and carried.get(rule['id']) and (n in kept or 'already has' in note(n))]
        if good: return ('misfire', 'a word rule also flags permitted text') if misfire else ('usable', None)
        if not mine: return 'lost', 'model left it out'
        if not any(rows[n]['type'].startswith('guideline') for n in mine): return ('misfire' if misfire else 'lost'), 'wrong type: a check where only advice works'
        return 'lost', skipped() or 'advice lost its meaning or exception'
    spans = []
    for k, i in enumerate(flag_i):
        _, start, length = rule['flags'][k]
        spans.append([h for h in hits.get(i, []) if h['start'] < start + length and start < h['start'] + h['len']])
    caught = all(spans)
    # Each wrong text that is flagged needs the gold's replacement among its suggestions.
    wrong = bool(rule['fix']) and any(s and any(h['use'] for h in s) and not any(h['use'] and right_use(h['use'], rule['fix'], rule['flags'][k][0], rule['flags'][k][1]) for h in s)
                                      for k, s in enumerate(spans))
    if caught and not wrong:
        return ('misfire', 'flags text that is correct') if misfire else ('usable', None)
    if not mine: return 'lost', 'model left it out' if not caught else 'left out, and the old replacement stays'
    checks = [n for n in mine if not rows[n]['type'].startswith('guideline')]
    if not checks: return 'lost', 'wrong type: advice instead of a check'
    live = [n for n in checks if n in kept]
    if not live: return 'lost', skipped() or 'importer rejected the row'
    if wrong: return 'lost', 'wrong replacement'
    if any(rows[n]['extra'] for n in checks): return 'lost', 'bad pattern: unescaped pipe'
    if any(rows[n]['type'].startswith('pattern') for n in live): return 'lost', 'bad pattern: misses cases'
    if any('first capital' in note(n) for n in mine): return 'lost', 'importer dropped a capital spelling'
    return 'lost', 'row does not cover every form'

def score(a):
    jobs, info = [], {}
    for m, g, n, message, name in runs(a):
        reply = P('cache', m, name + '.md')
        if not os.path.exists(reply): sys.exit('missing reply %s %s run %d' % (m, g, n))
        rules = gold(g); sentences, idx = [], []
        for r in rules:
            fi = list(range(len(sentences), len(sentences) + len(r['flags']))); sentences += [f[0] for f in r['flags']]
            oi = list(range(len(sentences), len(sentences) + len(r['oks']))); sentences += r['oks']
            idx.append((fi, oi))
        extra = must_not(rules)
        generic = list(range(len(sentences), len(sentences) + len(extra))); sentences += extra
        key = '%s|%s|%d' % (m, g, n)
        jobs.append({'id': key, 'guide': g, 'reply': reply, 'sentences': sentences})
        info[key] = (rules, idx, reply, sentences, generic)
    subprocess.run(['dotnet', 'build', HERE, '-nologo', '-v', 'q', '-c', 'Debug'], check=True, stdout=subprocess.DEVNULL)
    os.makedirs(P('out'), exist_ok=True)
    tmp = P('out', 'jobs.%s.json' % a.set); out = P('out', 'scored.%s.json' % a.set)
    json.dump(jobs, open(tmp, 'w', encoding='utf-8'))
    subprocess.run([P('bin', 'Debug', 'net48', 'FlareAI.ConvertScore.exe'), os.path.join(REPO, 'styleguide'), tmp, out], check=True)
    scored = json.load(open(out, encoding='utf-8'))
    with cf.ThreadPoolExecutor(6) as ex:
        verdicts = dict(zip(info, ex.map(lambda k: judge(k.split('|')[1], info[k][0], info[k][2]), info)))
    results = {}
    for k, (rules, idx, reply, sentences, generic) in info.items():
        s = scored[k]; rows = table(reply); verdict = verdicts[k]
        # A row is the kind the importer made it, which isn't always the kind the model typed.
        for r in s['rules']:
            if r['where'].startswith('Line ') and r['form'] and int(r['where'].split()[1]) in rows: rows[int(r['where'].split()[1])]['type'] = r['form']
        kept = {int(r['where'].split()[1]) for r in s['rules'] if r['where'].startswith('Line ') and not r.get('doubt')}
        doubted = {int(r['where'].split()[1]) for r in s['rules'] if r['where'].startswith('Line ') and r.get('doubt')}
        hits = {}
        for h in s['hits']: hits.setdefault(h['s'], []).append(h)
        ok_all = {i for _, oi in idx for i in oi} | set(generic)
        misrules = {h['rule'] for i in ok_all for h in hits.get(i, []) if h['imported']}
        notes = s['notes']
        fix = [x for x in notes if re.match(r'(Line|Row) \d+', x) and not re.search(r"already flag|already has|already in the list|right in some|so it's a", x)]
        meta = json.load(open(reply[:-3] + '.json'))
        base = {}
        for h in s['baseline']: base.setdefault(h['s'], []).append(h)
        covered = sum(1 for r, (fi, _) in zip(rules, idx) if fi and all(any(h['start'] < r['flags'][j][1] + r['flags'][j][2] and r['flags'][j][1] < h['start'] + h['len'] for h in base.get(i, [])) for j, i in enumerate(fi)))
        carried = meaning(k.split('|')[1], rules, rows, verdict)
        results[k] = {'gold': len(rules), 'covered_before': covered, 'misfires': len(misrules), 'generic_flagged': sum(1 for i in generic if any(h['imported'] for h in hits.get(i, []))),
                      'to_fix': len(fix) + len(doubted), 'doubted': len(doubted),
                      'invented': sum(1 for n in kept if n in verdict and not verdict[n][0]),
                      'unjudged': len(set(rows) - set(verdict)), 'truncated': meta['finish'] != 'stop', 'readable': s['read'], 'addError': s.get('addError'),
                      'rules': {r['id']: classify(r, rows, verdict, carried, kept, doubted, notes, hits, (fi, oi, blame(r, fi, oi, sentences, hits, misrules)))
                                for r, (fi, oi) in zip(rules, idx)}}
    json.dump(results, open(P('out', 'results.%s.json' % a.set), 'w'), indent=1)
    report(results, a)

def report(results, a):
    print('== prompt %s, set %s' % (sha(read(a.prompt)), a.set))
    def spread(v): return '%.1f (%.1f-%.1f)' % (statistics.mean(v), min(v), max(v))
    for m in a.models.split(','):
        per = []
        for n in range(1, a.runs + 1):
            mine = [v for k, v in results.items() if k.startswith(m + '|') and k.endswith('|%d' % n)]
            total = sum(v['gold'] for v in mine)
            usable = sum(1 for v in mine for st, _ in v['rules'].values() if st == 'usable')
            per.append((100.0 * usable / total, usable, total, sum(v['misfires'] for v in mine), sum(v['invented'] for v in mine),
                        sum(v['to_fix'] for v in mine), sum(v['truncated'] for v in mine), sum(v['unjudged'] for v in mine), sum(v['covered_before'] for v in mine), sum(v['generic_flagged'] for v in mine)))
        col = lambda i: [p[i] for p in per]
        print('%s %s: usable %% %s | usable %s of %d | sd %.1f | misfiring rules %s | invented %s | rows to fix %s | generic sentences flagged %s | truncated %s | unjudged rows %s | gold rules covered before import %d'
              % (m, a.set, spread(col(0)), spread(col(1)), per[0][2], statistics.pstdev(col(0)), spread(col(3)), spread(col(4)), spread(col(5)), spread(col(9)), col(6), col(7), per[0][8]))
        errs = [k for k, v in results.items() if k.startswith(m + '|') and (v['addError'] or not v['readable'])]
        if errs: print('  errors: %s' % errs)
    if a.set == 'heldout': return   # totals only
    for m in a.models.split(','):
        causes = {}
        for k, v in results.items():
            if not k.startswith(m + '|'): continue
            for st, why in v['rules'].values():
                if st != 'usable': causes[why] = causes.get(why, 0) + 1
        print('loss by cause, %s (rules per run of the set)' % m)
        for why, c in sorted(causes.items(), key=lambda x: -x[1]): print('  %5.1f  %s' % (c / a.runs, why))
        print('by guide, %s (mean usable of gold)' % m)
        for g in guides(a.set):
            v = [x for k, x in results.items() if k.startswith('%s|%s|' % (m, g))]
            print('  %-14s %.1f/%d' % (g, statistics.mean(sum(1 for st, _ in x['rules'].values() if st == 'usable') for x in v), v[0]['gold']))

def spot(a):
    random.seed(a.seed); cases = []
    for k, v in json.load(open(P('out', 'results.dev.json'))).items():
        m, g, n = k.split('|')
        for r in gold(g):
            if r['kind'] == 'G' and (not a.cause or v['rules'][r['id']][1] == a.cause): cases.append((m, g, int(n), r))
    by = {}
    for m, g, n, message, name in runs(a): by[(m, g, n)] = P('cache', m, name + '.md')
    for i, (m, g, n, r) in enumerate(random.sample(cases, min(a.n, len(cases))), 1):
        reply = by[(m, g, n)]; rows = table(reply); v = judge(g, gold(g), reply)
        mine = [(x, v[x][1]) for x in v if r['id'] in v[x][0]]
        ok = meaning(g, gold(g), rows, v).get(r['id'])
        print('%d. [%s %s] GOLD %s' % (i, m, g, r['statement']))
        for x, _ in mine: print('     row %s (%s): %s %s' % (x, rows[x]['type'], rows[x]['guideline'] or rows[x]['avoid'], rows[x]['write']))
        print('     => carried=%s' % ok)
        if not mine: print('     judge: no row carries it. Guideline rows: ' + ' / '.join(x['guideline'] for x in rows.values() if x['guideline'])[:700])

def spend(a):
    tot = {}
    for d in ('luna', 'sonnet', 'judge'):
        if not os.path.isdir(P('cache', d)): continue
        for f in os.listdir(P('cache', d)):
            if not f.endswith('.json'): continue
            x = json.load(open(P('cache', d, f))); u = x['usage']; _, _, _, i, o = MODELS[x['model']]
            c = (u.get('prompt_tokens', 0) * i + u.get('completion_tokens', 0) * o) / 1e6
            t = tot.setdefault(x['model'], [0, 0, []]); t[0] += 1; t[1] += c; t[2].append(x['secs'])
    for m, (n, c, s) in tot.items(): print('%s: %d calls, $%.2f, median %ds, max %ds' % (m, n, c, statistics.median(s), max(s)))

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    ap = argparse.ArgumentParser()
    ap.add_argument('cmd', choices=['gen', 'score', 'spot', 'spend'])
    ap.add_argument('--prompt', default=os.path.join(REPO, 'src', 'FlareAI.Flare', 'Templates', 'convert-prompt.txt'))
    ap.add_argument('--set', default='dev')
    ap.add_argument('--models', default='luna,sonnet'); ap.add_argument('--runs', type=int, default=3)
    ap.add_argument('--effort'); ap.add_argument('--cause'); ap.add_argument('--n', type=int, default=30); ap.add_argument('--seed', type=int, default=1)
    a = ap.parse_args()
    EFFORT = a.effort
    {'gen': gen, 'score': score, 'spot': spot, 'spend': spend}[a.cmd](a)
    if os.environ.get('CONVERT_USED'):
        with open(os.environ['CONVERT_USED'], 'a', encoding='utf-8') as f: f.write(''.join(u + '\n' for u in sorted(USED)))
