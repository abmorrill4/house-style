#!/usr/bin/env python3
"""The same figures for any range of changes, so before and after are measured the same way. Reads GitHub and a full clone. Changes nothing.
Faults are the ones filed while the range was the newest code, so some came from older changes. Both ranges count them the same way.

  measure.py rows FROM TO --out DIR [--faults CSV] [--days 7] [--events FILE]   one row for each merged change and each fault, then the summary
  measure.py sum DIR                                            the summary again, from the saved rows alone
  measure.py compare OLD_DIR NEW_DIR                            which differences are more than chance

FROM and TO are commits on main: what merged after FROM, up to and with TO. Exit code 2: something couldn't be read, so there is no result."""
import argparse, bisect, collections, concurrent.futures as cf, csv, datetime as dt, json, math, os, random, re, statistics, subprocess, sys
REPO = "abmorrill4/house-style"
PRODUCT = re.compile(r"^(src|styleguide|tools/FlareAI\.(Updater|Mcp))/")
LOOKING = {"look", "review", "audit", "offline_test", "ordinary tests", "dev_work", "other work"}          # found because we looked
UNCLEAR = {"unclear", "not said"}
met = lambda f: f["found_by"] not in LOOKING | UNCLEAR
class CantRead(Exception): pass
def git(*a):
    r = subprocess.run(["git", *a], capture_output=True, text=True, encoding="utf-8")
    if r.returncode: raise CantRead("git %s: %s" % (a[0], r.stderr.strip()[:200]))
    return r.stdout.strip()
def gh(path):
    for _ in range(3):
        r = subprocess.run(["gh", "api", "repos/%s/%s" % (REPO, path)], capture_output=True, text=True, encoding="utf-8")
        if r.returncode == 0: return json.loads(r.stdout)
    raise CantRead("GitHub %s: %s" % (path[:60], r.stderr.strip()[:160]))
def pages(path, key=None):
    out, n = [], 1
    while True:
        d = gh(path + ("&" if "?" in path else "?") + "per_page=100&page=%d" % n); d = d[key] if key else d; out += d
        if len(d) < 100: return out
        n += 1
when = lambda s: dt.datetime.fromisoformat(s.replace("Z", "+00:00"))
hours = lambda a, b: round((b - a).total_seconds() / 3600, 2)

REVIEW = re.compile(r"(?i)\breview(ed)?\b.*\b[0-9a-f]{7,40}\b")               # a review is written down when it names the commit it was at. Same rule before and after
LOOK = re.compile(r"^Look: *[0-9a-f]{7,40}\b", re.M)
def refusals(shas):
    """What the process check turned away on GitHub, commit by commit. GitHub keeps each reason with the commit."""
    out = []
    for c in shas:
        for run in gh("commits/%s/check-runs?check_name=process&filter=all&per_page=100" % c)["check_runs"]:
            if run["conclusion"] == "failure": out += [dict(commit=c[:10], at=run["completed_at"], rule=x["title"].replace("Refused ", ""), text=x["message"]) for x in gh("check-runs/%d/annotations?per_page=50" % run["id"]) if (x["title"] or "").startswith("Refused ")]
    return out
def rows(a, b, faults, days, out, events=None):
    if git("rev-parse", "--is-shallow-repository") == "true": raise CantRead("needs a full clone")
    a, b = git("rev-parse", a + "^{commit}"), git("rev-parse", b + "^{commit}"); os.makedirs(out, exist_ok=True)
    line = [l.split() for l in git("log", "--first-parent", "--reverse", "--format=%H %cI %P", a + ".." + b).splitlines()]
    tips = [(when(git("log", "-1", "--format=%cI", a)), a)] + [(when(l[1]), l[0]) for l in line]; at = [t for t, _ in tips]
    releases = sorted((when(r["published_at"]), r["tag_name"]) for r in pages("releases") if not r["draft"])
    def one(l):                                                                  # one change: its row, or why it's left out
        c, day, *parents = l
        m = re.match(r"Merge pull request #(\d+)", git("log", "-1", "--format=%s", c))
        if not m or len(parents) < 2: return None, git("log", "-1", "--format=%h %s", c)
        n = int(m.group(1)); pr = gh("pulls/%d" % n)
        if pr["user"]["login"].startswith("dependabot"): return None, "#%d dependency" % n
        every = pages("pulls/%d/commits" % n); own = [x for x in every if len(x["parents"]) < 2]; fs = pages("pulls/%d/files" % n)
        size = sum(f["additions"] + f["deletions"] for f in fs if PRODUCT.match(f["filename"]) and f["filename"] != "src/FlareAI.Flare/whats-new.md")
        note = " ".join(f.get("patch") or "" for f in fs if f["filename"].startswith("changes/") and f["status"] == "added")
        kind = "none" if not size else "fix" if "Kind: Fixed" in note or re.match(r"(?i)fix|.*\bno longer\b", pr["title"]) else "feature or change"
        runs = [r for r in pages("actions/workflows/build.yml/runs?branch=%s&event=pull_request" % pr["head"]["ref"].replace("#", "%23"), "workflow_runs") if r["head_sha"] in {x["sha"] for x in every} | {pr["head"]["sha"]}]
        real = [r for r in runs if r["conclusion"] in ("success", "failure")]; by = collections.defaultdict(list)
        for r in real: by[r["head_sha"]].append(r)
        flips = sum({"success", "failure"} <= {r["conclusion"] for r in v} for v in by.values()) + sum(r["run_attempt"] > 1 for r in real if len(by[r["head_sha"]]) == 1)
        last = max((when(r["created_at"]) for r in by.get(pr["head"]["sha"], [])), default=None)
        same = None if last is None else tips[bisect.bisect_right(at, last) - 1][1] == parents[0]               # main stood where the last run saw it
        coms = pages("issues/%d/comments" % n) + pages("pulls/%d/reviews" % n); rec = next((f for f in fs if re.match(r"process/records/[^/]+\.md$", f["filename"]) and f["status"] == "added"), None); text = git("show", c + ":" + rec["filename"]) if rec else "" ; body = pr["body"] or ""; merged = when(pr["merged_at"])
        t = [when(x["commit"]["author"]["date"]) for x in own]; first, done = (min(t), max(t)) if t else (merged, merged)
        rel = next((x for x in releases if x[0] > merged), None)
        return dict(number=n, commit=c[:10], merged_at=pr["merged_at"], kind=kind, product_lines=size, files=len(fs), commits=len(own), first_to_merge_h=hours(first, merged), first_to_last_commit_h=hours(first, done),
            last_commit_to_merge_h=hours(done, merged), merge_to_release_h=hours(merged, rel[0]) if rel else "", release=rel[1] if rel else "", full_runs=len(real), runs_repeated_on_a_commit=sum(len(v) - 1 for v in by.values()),
            failed_then_passed=flips, merge_reran_same_files="" if same is None else int(same), review_written=int(any(REVIEW.search(x["body"] or "") for x in coms) or bool(LOOK.search(text))), review_mentioned=int(bool(re.search(r"(?i)\breview", body))),
            live_run_named=int(bool(re.search(r"(?i)(live tests?|real Flare|test VM|on the VM)", body))), plan_named=int(bool(re.search(r"(?i)\bplan\b|/issues/\d+|(fixes|closes|for) #\d+", body))), record=int(bool(rec)), looks=len(LOOK.findall(text)), looked_by="; ".join(re.findall(r"^By: *(.+)$", text, re.M)), refused=" ".join(x["rule"] for x in refusals([x["sha"] for x in every])) if rec else "", title=pr["title"]), None
    with cf.ThreadPoolExecutor(8) as pool: got = list(pool.map(one, line))         # side by side, kept in order
    out_rows, skipped = [x for x, _ in got if x], [y for _, y in got if y]
    start, end = when(git("log", "-1", "--format=%cI", a)), when(git("log", "-1", "--format=%cI", b)); close = end + dt.timedelta(days=days); known = {}
    if faults: known = {r["number"]: r for r in csv.DictReader(open(faults, encoding="utf-8")) if r["kind"] == "product"}
    seen = []
    for i in pages("issues?state=all&labels=bug&since=" + start.strftime("%Y-%m-%dT%H:%M:%SZ")):
        t = when(i["created_at"])
        if "pull_request" in i or not start < t <= close: continue
        k = known.get(str(i["number"])); f = re.search(r"^Found by: *(.+)$", i["body"] or "", re.M)
        if k is None and faults and t <= max((when(r["created"] + "T23:59:59Z") for r in known.values()), default=t): continue     # read before and not a product fault
        if k is None and re.search(r"^In: *(test|tool)", i["body"] or "", re.M): continue                                                 # our own tests and tools aren't the product
        seen.append(dict(number=i["number"], created_at=i["created_at"], days_after_range=round((t - end).total_seconds() / 86400, 1) if t > end else 0, found_by=k["found_by"] if k else f.group(1).strip() if f else "not said", title=i["title"]))
    kept = []
    if events:                                                                   # what never merged, and what each task used, from the coordinator's own file
        with open(events, encoding="utf-8") as fh: kept = [dict(at=e["at"], what=e["what"], pieces=" ".join(e["pieces"]), rules=" ".join(e["rules"]), text=e["text"]) for e in map(json.loads, filter(str.strip, fh)) if start < when(e["at"]) <= end]
    for name, rs in (("changes.csv", out_rows), ("faults.csv", seen), ("events.csv", kept)):
        with open(os.path.join(out, name), "w", encoding="utf-8", newline="") as fh:
            if rs: w = csv.DictWriter(fh, list(rs[0])); w.writeheader(); w.writerows(rs)
    now = dt.datetime.now(dt.timezone.utc)
    json.dump(dict(repo=REPO, from_commit=a, to_commit=b, start=start.isoformat(), end=end.isoformat(), fault_days=days, faults_close=close.isoformat(), faults_final=now >= close, read_at=now.isoformat(timespec="seconds"), left_out=skipped), open(os.path.join(out, "range.json"), "w"), indent=1)
    return summary(out)

def load(d):
    rd = lambda n: list(csv.DictReader(open(os.path.join(d, n), encoding="utf-8"))) if os.path.getsize(os.path.join(d, n)) else []
    return rd("changes.csv"), rd("faults.csv"), json.load(open(os.path.join(d, "range.json")))
def handed(d):
    p = os.path.join(d, "events.csv")
    if not os.path.exists(p) or not os.path.getsize(p): return []
    with open(p, encoding="utf-8") as fh: return list(csv.DictReader(fh))
def rate(k, n):                                                                  # count, base and the 95% interval beside every rate
    if not n: return dict(count=k, of=n, rate=None)
    z = 1.96; p = k / n; c = (p + z * z / 2 / n) / (1 + z * z / n); h = z * math.sqrt(p * (1 - p) / n + z * z / 4 / n / n) / (1 + z * z / n)
    return dict(count=k, of=n, percent=round(100 * p), low=round(100 * max(0, c - h)), high=round(100 * min(1, c + h)))
def med(v): return dict(median=round(statistics.median(v), 1), middle_half=[round(x, 1) for x in statistics.quantiles(v, n=4)[::2]], of=len(v)) if len(v) > 3 else dict(median=None, of=len(v))
SIZES = (("small, under 100 lines", 1, 100), ("middle, 100 to 999", 100, 1000), ("large, 1,000 and up", 1000, 10 ** 9))
def summary(d):
    ch, fa, r = load(d); pr = [c for c in ch if int(c["product_lines"])]; num = lambda k, s=ch: [float(c[k]) for c in s if c[k] != ""]
    reached = [f for f in fa if met(f)]
    s = dict(range={k: r[k] for k in ("from_commit", "to_commit", "start", "end", "faults_close", "faults_final")}, changes=len(ch), product_changes=len(pr),
        kinds=dict(collections.Counter(c["kind"] for c in pr)), sizes={n: sum(lo <= int(c["product_lines"]) < hi for c in pr) for n, lo, hi in SIZES},
        quality=dict(faults_after_merging=len(fa), per_10_product_changes=round(10 * len(fa) / len(pr), 1) if pr else None, met_by_a_person_or_flare=len(reached), found_by_looking=sum(f["found_by"] in LOOKING for f in fa), finder_unclear=sum(f["found_by"] in UNCLEAR for f in fa), found_by=dict(collections.Counter(f["found_by"] for f in fa))),
        speed=dict(first_commit_to_merge_h=med(num("first_to_merge_h", pr)), of_that_after_the_last_commit_h=med(num("last_commit_to_merge_h", pr)), merge_to_release_h=med(num("merge_to_release_h", pr)), by_size={n: med([float(c["first_to_merge_h"]) for c in pr if lo <= int(c["product_lines"]) < hi]) for n, lo, hi in SIZES}),
        waste=dict(full_runs=sum(int(c["full_runs"]) for c in ch), repeated_on_the_same_commit=sum(int(c["runs_repeated_on_a_commit"]) for c in ch), merges_that_ran_the_same_files_again=rate(sum(int(c["merge_reran_same_files"]) for c in ch if c["merge_reran_same_files"] != ""), sum(c["merge_reran_same_files"] != "" for c in ch)), failed_then_passed_unchanged=sum(int(c["failed_then_passed"]) for c in ch)),
        discipline=dict(written_review_naming_a_commit=rate(sum(int(c["review_written"]) for c in pr), len(pr)), the_same_for_every_change=rate(sum(int(c["review_written"]) for c in ch), len(ch)), review_mentioned=rate(sum(int(c["review_mentioned"]) for c in pr), len(pr)), live_run_mentioned=rate(sum(int(c["live_run_named"]) for c in pr), len(pr)), plan_or_issue_named=rate(sum(int(c["plan_named"]) for c in pr), len(pr)), full_record=rate(sum(int(c["record"]) for c in pr), len(pr))))
    ev = handed(d); out = collections.Counter(e["pieces"] for e in ev if e["what"] == "handed out"); n = lambda w: sum(e["what"] == w for e in ev)
    s["turned_away"] = dict(on_github=dict(collections.Counter(x for c in ch for x in (c.get("refused") or "").split())), at_merge=dict(collections.Counter(x for e in ev if e["what"] == "merge refused" for x in e["rules"].split())))
    s["dropped"] = dict(handed_out=len(out), started_again=sum(v - 1 for v in out.values()), stopped=n("stopped"), passed_on=n("passed on"), why=[e["text"] for e in ev if e["what"] in ("stopped", "passed on")]) if ev else "no events file for this range"
    s["used"] = [e["pieces"] + ": " + e["text"] for e in ev if e["what"] == "used"]; s["looked_by"] = dict(collections.Counter(x for c in ch for x in (c.get("looked_by") or "").split("; ") if x))
    if pr and fa: l0 = len(fa) / len(pr); s["quality"]["product_changes_needed_to_see_faults_halved"] = math.ceil(7.85 * 1.5 * l0 / (l0 / 2) ** 2)      # Poisson, 5% and 80%
    json.dump(s, open(os.path.join(d, "summary.json"), "w", encoding="utf-8"), indent=1); return s
def binom(k, n, p):                                                              # exact, two sided
    q = [math.comb(n, i) * p ** i * (1 - p) ** (n - i) for i in range(n + 1)]; return min(1.0, sum(x for x in q if x <= q[k] * (1 + 1e-9)))
def compare(a, b):
    (ca, fa, ra), (cb, fb, rb) = load(a), load(b)
    if ra["fault_days"] != rb["fault_days"]: raise CantRead("the two ranges give faults a different number of days to appear")
    pa, pb = ([c for c in x if int(c["product_lines"])] for x in (ca, cb)); out = []
    if not pa or not pb: return [("everything", "too few product changes: %d and %d" % (len(pa), len(pb)), None)]
    final = ra["faults_final"] and rb["faults_final"]
    if not final: out.append(("faults", "too early: the days for faults to appear aren’t over for both", None))
    for name, x, y in (("faults after merging", fa, fb), ("faults a person or Flare met", *[[f for f in s if met(f)] for s in (fa, fb)])):
        if final and len(x) + len(y): out.append((name, "%d in %d changes, then %d in %d" % (len(x), len(pa), len(y), len(pb)), binom(len(y), len(x) + len(y), len(pb) / (len(pa) + len(pb)))))
    rnd = random.Random(1)
    for name, k in (("first commit to merge", "first_to_merge_h"), ("merge to release", "merge_to_release_h")):                                          # like with like: shuffled only inside a size
        cell = lambda c: next(n for n, lo, hi in SIZES if lo <= int(c["product_lines"]) < hi); x, y = ([(cell(c), float(c[k])) for c in s if c[k] != ""] for s in (pa, pb))
        both = sorted({n for n, _ in x} & {n for n, _ in y}); x, y = [v for v in x if v[0] in both], [v for v in y if v[0] in both]
        if min(len(x), len(y)) < 8: out.append((name, "too few alike: %d and %d" % (len(x), len(y)), None)); continue
        def gap(x, y): return sum((statistics.median([v for m, v in y if m == n]) - statistics.median([v for m, v in x if m == n])) * sum(m == n for m, _ in x + y) for n in both) / len(x + y)
        g, hit = gap(x, y), 0
        for _ in range(2000):
            p, q = [], []
            for n in both:
                z = [v for v in x + y if v[0] == n]; rnd.shuffle(z); j = sum(m == n for m, _ in x); p += z[:j]; q += z[j:]
            hit += abs(gap(p, q)) >= abs(g) - 1e-9
        out.append((name, "median changed by %+.1f hours, same sizes compared, %d and %d changes" % (g, len(x), len(y)), (hit + 1) / 2001))
    return out
def main(v):
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter); p.add_argument("cmd"); p.add_argument("args", nargs="+"); p.add_argument("--out"); p.add_argument("--faults"); p.add_argument("--events"); p.add_argument("--days", type=int, default=7); a = p.parse_args(v)
    if a.cmd == "rows": print(json.dumps(rows(*a.args, a.faults, a.days, a.out, a.events), indent=1))
    elif a.cmd == "sum": print(json.dumps(summary(a.args[0]), indent=1))
    elif a.cmd == "compare":
        for n, t, q in compare(*a.args): print("%-30s %s%s" % (n, t, "" if q is None else ". " + ("REAL" if q < 0.05 else "could be chance") + " (p %.3f)" % q))
    else: p.error("no command called " + a.cmd)
if __name__ == "__main__":
    try: main(sys.argv[1:])
    except SystemExit: raise
    except BaseException as e: print("COULDN’T READ, so no result: %s: %s" % (type(e).__name__, e)); sys.exit(2)
