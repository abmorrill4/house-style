"""Checks the authored sentences and writes what the second model is asked about.  python -I written.py prepare|split"""
import collections, glob, hashlib, json, os, re, sys

ROOT = os.path.join(os.environ["HS_LARGE"], "written")
REPO = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", "..", "tests", "grammar")
MARK = re.compile(r"\[\[([a-z-]+)\|(.*?)\|(.*?)\]\]")
h = lambda s: hashlib.sha256(s.encode("utf-8")).hexdigest()


def read(pattern):
    for f in sorted(glob.glob(os.path.join(ROOT, pattern))):
        for line in open(f, encoding="utf-8-sig"):
            try:
                yield json.loads(line)
            except ValueError:
                pass


def bad(s):
    return any(c in s for c in "&<>`") or len(s) < 2


def prepare():
    seen, out = set(), []
    for r in read("obvious-[0-9]*.jsonl"):
        marks = MARK.findall(r.get("text", ""))
        if len(marks) != 1:
            continue
        kind, typed, fixed = marks[0]
        good = MARK.sub(lambda m: m.group(3).split("~")[0], r["text"])
        key = good.lower()
        if key in seen or bad(good) or typed in fixed.split("~") or "|" in good or "[" in good:
            continue
        seen.add(key)
        out.append({"kind": kind, "text": r["text"], "sentence": good})
    write("obvious-all.jsonl", out)
    print("obvious", len(out))
    seen, out = set(), []
    for r in read("correct-[0-9]*.jsonl"):
        s = r.get("sentence", "").strip()
        if s.lower() in seen or bad(s) or "[[" in s:
            continue
        seen.add(s.lower())
        e = r.get("element", "p")
        out.append({"category": r.get("category", ""), "element": e if e in ("p", "li", "h2", "td") else "p", "sentence": s})
    write("correct-all.jsonl", out)
    print("correct", len(out))


def write(name, rows):
    with open(os.path.join(ROOT, name), "w", encoding="utf-8", newline="\n") as f:
        for r in rows:
            f.write(json.dumps(r, ensure_ascii=False) + "\n")


def take(rows, n, group):
    """n rows, each group giving its share."""
    groups = collections.defaultdict(list)
    for r in sorted(rows, key=lambda r: h(r["sentence"])):
        groups[r[group]].append(r)
    out = []
    while len(out) < n and any(groups.values()):
        for k in sorted(groups):
            if groups[k] and len(out) < n:
                out.append(groups[k].pop(0))
    return out


def split():
    for name, n, group in (("obvious", 600, "kind"), ("correct", 1500, "element")):
        rows = list(read(name + "-confirmed.jsonl"))
        picked = take(rows, n, group)
        picked.sort(key=lambda r: (r[group], h(r["sentence"])))
        for half, first in (("open", 0), ("sealed", 1)):
            out = []
            for i, r in enumerate(picked[first::2]):
                row = {"id": "h%s%s%03d" % (name[0], half[0], i), "topic": "DigitalBanking/Content/mfa/remove-a-verification-method.htm",
                       "element": r.get("element", "p"), "text": r.get("text", r["sentence"]), "protected": [], "part": "heldout-" + name}
                out.append(row)
            path = os.path.join(REPO, "heldout-%s-%s.jsonl" % (name, half))
            with open(path, "w", encoding="utf-8", newline="\n") as f:
                for r in out:
                    f.write(json.dumps(r, ensure_ascii=False) + "\n")
        print(name, len(rows), "confirmed", len(picked), "taken", dict(collections.Counter(r[group] for r in picked)))


{"prepare": prepare, "split": split}[sys.argv[1]]()
