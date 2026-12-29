"""Scores the large sets from the readers' verdicts (docs/testing/GRAMMAR.md, "Large sets"). Prints totals only.

    python -I -X utf8 score.py <work folder> third     writes what a third reader has to decide
    python -I -X utf8 score.py <work folder> key <set>   writes the verdicts on one set's changes (read the open half only)
    python -I -X utf8 score.py <work folder> report    writes report-tables.md and scores.json in the work folder

Verdicts are in judge/r1, judge/r2 (shard-NNN.txt) and judge/third (third-NNN.txt), one line an item: "N verdict [kind]".
The proofread sample is miss/sample.json, miss/marks-r1.jsonl and miss/marks-r2.jsonl.
"""
import collections, difflib, glob, json, os, re, sys

import numpy

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pool

SYSTEMS = pool.SYSTEMS
NAMES = {"harper": "Harper", "lt": "LanguageTool", "ltn": "LanguageTool with n-grams", "checks": "Our checks (no AI)", "full": "Full pipeline"}
VERDICT = re.compile(r"\s*(\d+)\s+(ok|harm|taste|either)\b[ \t]*([A-Za-z-]*)")
MARK = re.compile(r"\[\[([^|\]]*)\|([^|\]]*)\|([^\]]*)\]\]")
TOKEN = re.compile(r"\w+|\s+|[^\w\s]")
THIRD = 500
ROUNDS = 2000


def verdicts(path):
    found = {}
    if os.path.exists(path):
        with open(path, encoding="utf-8-sig") as f:
            for line in f:
                m = VERDICT.match(line)
                if m:
                    found[int(m.group(1))] = (m.group(2), m.group(3).lower())
    return found


def spans(a, b):
    """The parts of a that b changes, as character ranges. An insertion is an empty range."""
    x, y = TOKEN.findall(a), TOKEN.findall(b)
    at = [0]
    for token in x:
        at.append(at[-1] + len(token))
    found = []
    for tag, i, j, _, _ in difflib.SequenceMatcher(None, x, y, autojunk=False).get_opcodes():
        if tag == "equal":
            continue
        start, end = at[i], at[j]
        if found and start - found[-1][1] <= 2:
            found[-1][1] = max(found[-1][1], end)
        else:
            found.append([start, end])
    return [tuple(s) for s in found]


def touch(a, b):
    return a[0] <= b[1] + 1 and b[0] <= a[1] + 1


class Work:
    def __init__(self, folder):
        self.folder = folder
        self.judge = os.path.join(folder, "judge")
        self.rows = {}
        for path in glob.glob(os.path.join(folder, "sets", "*", "inputs.jsonl")):
            self.rows[os.path.basename(os.path.dirname(path))] = {r["id"]: r for r in pool.lines(path)}
        with open(os.path.join(self.judge, "pool.json"), encoding="utf-8") as f:
            data = json.load(f)
        self.items, self.shards, self.stats = data["items"], data["shards"], data["stats"]
        self.first, self.second = {}, {}
        for n, shard in enumerate(self.shards):
            a = verdicts(os.path.join(self.judge, "r1", "shard-%03d.txt" % n))
            b = verdicts(os.path.join(self.judge, "r2", "shard-%03d.txt" % n))
            for i, key in enumerate(shard):
                if i in a:
                    self.first[key] = a[i]
                if i in b:
                    self.second[key] = b[i]
        self.marks()

    def marks(self):
        """The errors the two proofreaders marked, matched into one list. One reader's alone becomes an item to judge."""
        with open(os.path.join(self.folder, "miss", "sample.json"), encoding="utf-8") as f:
            self.sample = json.load(f)
        where = {i: s for s, rows in self.rows.items() if s in ("open", "sealed") for i in rows}
        read = []
        for reader in (1, 2):
            found, skipped = collections.defaultdict(list), 0
            for row in pool.lines(os.path.join(self.folder, "miss", "marks-r%d.jsonl" % reader)):
                block = where.get(row.get("id"))
                if block is None or "text" not in row:
                    skipped += 1
                    continue
                plain, at, marks = "", 0, []
                for m in MARK.finditer(row["text"]):
                    plain += row["text"][at:m.start()]
                    marks.append((len(plain), len(plain) + len(m.group(2)), m.group(3).split("~")[0], m.group(1)))
                    plain += m.group(2)
                    at = m.end()
                plain += row["text"][at:]
                if plain != self.rows[block][row["id"]]["input"]:
                    skipped += 1
                    continue
                found[row["id"]] = marks
            read.append((found, skipped))
        self.marked = []  # (set, id, range, kind, key of the item a third reader judges, or None when both marked it)
        self.mark_counts = {"reader1": sum(map(len, read[0][0].values())), "reader2": sum(map(len, read[1][0].values())),
                            "unreadable_lines": read[0][1] + read[1][1]}
        for block in sorted(set(read[0][0]) | set(read[1][0])):
            a, b = read[0][0].get(block, []), read[1][0].get(block, [])
            name = where[block]
            used = set()
            for m in a:
                match = next((n for n, o in enumerate(b) if n not in used and touch(m[:2], o[:2])), None)
                if match is None:
                    self.marked.append((name, block, m[:2], m[3], self.single(name, block, m)))
                else:
                    used.add(match)
                    self.marked.append((name, block, m[:2], m[3], None))
            for n, m in enumerate(b):
                if n not in used:
                    self.marked.append((name, block, m[:2], m[3], self.single(name, block, m)))

    def single(self, name, block, mark):
        text = self.rows[name][block]["input"]
        after = text[:mark[0]] + mark[2] + text[mark[1]:]
        return "mark|%s|%s|%s" % (name, block, after)

    def thirds(self):
        path = os.path.join(self.judge, "third.json")
        if not os.path.exists(path):
            return []
        with open(path, encoding="utf-8") as f:
            return json.load(f)

    def third_verdicts(self):
        found = {}
        for n, shard in enumerate(self.thirds()):
            v = verdicts(os.path.join(self.judge, "third", "third-%03d.txt" % n))
            for i, key in enumerate(shard):
                if i in v:
                    found[key] = v[i]
        return found

    def write_third(self):
        before = self.thirds()
        given = {k for shard in before for k in shard}
        keys = [k for k in self.first if k in self.second and self.first[k][0] != self.second[k][0]]
        keys += [m[4] for m in self.marked if m[4]]
        keys = sorted(set(keys) - given, key=lambda k: pool.stable("third", k))
        shards = [keys[i:i + THIRD] for i in range(0, len(keys), THIRD)]
        os.makedirs(os.path.join(self.judge, "third"), exist_ok=True)
        for n, shard in enumerate(shards, len(before)):
            with open(os.path.join(self.judge, "third-%03d.txt" % n), "w", encoding="utf-8", newline="\n") as f:
                for i, key in enumerate(shard):
                    if key.startswith("mark|"):
                        _, name, block, value = key.split("|", 3)
                        kind = "change"
                    else:
                        item = self.items[key]
                        name, block, value, kind = item["set"], item["id"], item["value"], item["kind"]
                    row = self.rows[name][block]
                    element = pool.ELEMENT.get(row["element"], "heading")
                    text = row["input"]
                    if kind == "flag":
                        a, b = (int(x) for x in value.split(":"))
                        f.write("%d [%s]\nFLAGGED: %s\n\n" % (i, element, pool.cut(text[:a] + "\u27e6" + text[a:b] + "\u27e7" + text[b:], a, b + 2)))
                    else:
                        head, old, new = pool.bounds(text, value)
                        f.write("%d [%s]\nBEFORE: %s\nAFTER: %s\n\n" % (i, element, pool.cut(text, head, old), pool.cut(value, head, new)))
        with open(os.path.join(self.judge, "third.json"), "w", encoding="utf-8") as f:
            json.dump(before + shards, f)
        print(len(keys), "to decide in", len(shards), "new files, numbered from", len(before))

    def settle(self):
        """One verdict an item, and how far the two readers agreed."""
        third = self.third_verdicts()
        final, missing = {}, 0
        both = [k for k in self.items if k in self.first and k in self.second]
        for key, item in self.items.items():
            if item["known"]:
                final[key] = ("ok", "")
                continue
            a, b = self.first.get(key), self.second.get(key)
            if a is None or b is None:
                missing += 1
                continue
            if a[0] == b[0]:
                final[key] = (a[0], a[1] or b[1])
            elif key in third:
                c = third[key]
                final[key] = next(((v[0], v[1]) for v in (a, b) if v[0] == c[0]), ("taste", ""))
            else:
                missing += 1
        same = sum(self.first[k][0] == self.second[k][0] for k in both) / max(1, len(both))
        first = collections.Counter(self.first[k][0] for k in both)
        second = collections.Counter(self.second[k][0] for k in both)
        chance = sum(first[v] * second[v] for v in first) / max(1, len(both)) ** 2
        right = [k for k in both if self.first[k][0] == "ok" or self.second[k][0] == "ok"]
        self.agreement = {"judged_by_two": len(both), "agree": same, "kappa": (same - chance) / max(1e-9, 1 - chance),
                          "agree_where_either_said_ok": sum(self.first[k][0] == self.second[k][0] for k in right) / max(1, len(right)),
                          "no_verdict": missing}
        return final, third

    def score(self):
        final, third = self.settle()
        blocks = collections.defaultdict(list)
        for key, item in self.items.items():
            if key not in final:
                continue
            verdict, kind = final[key]
            text = self.rows[item["set"]][item["id"]]["input"]
            if item["kind"] == "flag":
                changed = [tuple(int(x) for x in item["value"].split(":"))]
            else:
                changed = spans(text, item["value"])
            blocks[item["set"], item["id"]].append((key, item, verdict, kind, changed))
        # The errors: every place a right fix changes, smallest first, so that one wide fix covers two errors and does not join them.
        errors = {}
        for name, rows in self.rows.items():
            for i, row in rows.items():
                found = []
                here = blocks.get((name, i), [])
                if name.startswith("obvious"):
                    found = [[s, []] for s in spans(row["input"], row["want"][0])]
                    found = found[:1] if len(found) < 2 else [[(found[0][0][0], found[-1][0][1]), []]]
                    for _, item, verdict, kind, changed in here:
                        if verdict == "ok" and item["kind"] == "change" and any(touch(s, found[0][0]) for s in changed):
                            found[0][1].append(kind)
                    found[0][1] = [row["kind"]]
                else:
                    right = sorted(((s, kind) for _, item, verdict, kind, changed in here if verdict == "ok" and item["kind"] == "change" for s in changed),
                                   key=lambda x: (x[0][1] - x[0][0], x[0]))
                    for s, kind in right:
                        near = [e for e in found if touch(s, e[0])]
                        for e in near:
                            e[1].append(kind)
                        if not near:
                            found.append([s, [kind]])
                errors[name, i] = [(e[0], (collections.Counter(k for k in e[1] if k).most_common(1) or [("other", 0)])[0][0]) for e in found]
        return final, third, blocks, errors

    def units(self, blocks, errors):
        """Counts a project (a sentence, for the written sets), which is what gets resampled."""
        units = collections.defaultdict(collections.Counter)
        kinds = collections.defaultdict(collections.Counter)
        for name, rows in self.rows.items():
            for i, row in rows.items():
                u = units[name, row["project"]]
                u["words"] += row["words"]
                u["blocks"] += 1
                here = blocks.get((name, i), [])
                for _, kind in errors[name, i]:
                    u["errors"] += 1
                    u["errors_grammar"] += kind != "misspelling"
                    kinds[name, kind]["errors"] += 1
                for system in SYSTEMS:
                    mine = [h for h in here if system in h[1]["by"]]
                    changes = [h for h in mine if h[1]["kind"] == "change"]
                    for verdict in ("ok", "taste", "harm", "either"):
                        u[system, verdict] += sum(h[2] == verdict for h in changes)
                        u[system, "auto_" + verdict] += sum(h[2] == verdict and h[1]["by"][system] for h in changes)
                    u[system, "flags"] += sum(h[1]["kind"] == "flag" for h in mine)
                    u[system, "flags_ok"] += sum(h[1]["kind"] == "flag" and h[2] == "ok" for h in mine)
                    u[system, "alarmed"] += any(h[2] in ("harm", "taste") for h in mine)
                    for prefix, chosen in (("", changes), ("auto_", [h for h in changes if h[1]["by"][system]])):
                        right = [s for h in chosen if h[2] == "ok" for s in h[4]]
                        for span, kind in errors[name, i]:
                            if any(touch(s, span) for s in right):
                                u[system, prefix + "fixed"] += 1
                                if not prefix:
                                    u[system, "fixed_grammar"] += kind != "misspelling"
                                    kinds[name, kind][system] += 1
        return units, kinds

    def missed(self, blocks, errors, third):
        units = collections.defaultdict(collections.Counter)
        for name, block, span, kind, key in self.marked:
            u = units[self.rows[name][block]["project"]]
            if key is not None:
                if key not in third:
                    u["unjudged"] += 1
                    continue
                if third[key][0] != "ok":
                    u["rejected"] += 1
                    continue
            u["confirmed"] += 1
            u["both"] += key is None
            pooled = [e for e, _ in errors[name, block]]
            flagged = [h for h in blocks.get((name, block), []) if h[2] == "ok"]
            found = any(touch(span, e) for e in pooled) or any(touch(span, s) for h in flagged for s in h[4])
            u["missed"] += not found
            u[name + "_confirmed"] += 1
            u[name + "_missed"] += not found
        return units


def add(counters):
    total = collections.Counter()
    for c in counters:
        total.update(c)
    return total


def ratio(a, b, times=1.0):
    if isinstance(a, numpy.ndarray) or isinstance(b, numpy.ndarray):
        a, b = numpy.broadcast_arrays(numpy.asarray(a, float), numpy.asarray(b, float))
        return numpy.divide(times * a, b, out=numpy.full(a.shape, numpy.nan), where=b != 0)
    return times * a / b if b else float("nan")


class Totals(dict):
    def __missing__(self, key):
        return 0


DRAWN = {}


def resampled(units):
    """The totals of every round, worked out once for a list of units."""
    if id(units) not in DRAWN:
        keys = sorted({k for u in units for k in u}, key=repr)
        counts = numpy.array([[u.get(k, 0) for k in keys] for u in units], float)
        weights = numpy.random.RandomState(7).multinomial(len(units), [1.0 / len(units)] * len(units), size=ROUNDS)
        totals = weights.astype(float) @ counts
        DRAWN[id(units)] = units, Totals((k, totals[:, n]) for n, k in enumerate(keys))
    return DRAWN[id(units)][1]


def interval(units, value):
    """95 percent, resampling the units with replacement."""
    found = numpy.broadcast_to(numpy.asarray(value(resampled(units)), float), (ROUNDS,))
    found = numpy.sort(found[~numpy.isnan(found)])
    if not len(found):
        return float("nan"), float("nan")
    return found[int(.025 * len(found))], found[int(.975 * len(found)) - 1]


def show(units, value, digits=1):
    v = value(add(units))
    if v != v:
        return "-"
    low, high = interval(units, value)
    return "%.*f (%.*f to %.*f)" % (digits, v, digits, low, digits, high)


def table(head, rows):
    return ["| " + " | ".join(head) + " |", "|" + "---|" * len(head)] + ["| " + " | ".join(str(c) for c in r) + " |" for r in rows] + [""]


def key(work, half):
    """The verdict on every change proposed for one set, for the bench to measure Fix Grammar's list against."""
    final, _ = work.settle()
    path = os.path.join(work.folder, "verdicts-%s.jsonl" % half)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        for k, item in work.items.items():
            if item["set"] == half and item["kind"] == "change" and k in final:
                f.write(json.dumps({"id": item["id"], "after": item["value"], "verdict": final[k][0]}) + "\n")
    print("written", path)


def levels(work, path):
    """What the lines of Fix Grammar's list at each level do on the sets the file has lines for. Totals only."""
    _, _, blocks, errors = work.score()
    lines = pool.lines(path)
    for title, name in (("real documentation, open half", "open"), ("obvious errors, open", "obvious-open"),
                        ("correct sentences, open", "correct-open")):
        rows = work.rows[name]
        if not any(line["set"] == name for line in lines):
            continue
        words = sum(r["words"] for r in rows.values())
        total = sum(len(errors[name, i]) for i in rows)
        for label, wanted in (("High", {"High"}), ("Change All at its default, Medium and High", {"High", "Medium"}), ("all rows shown", {"High", "Medium", "Low"})):
            count, fixed = collections.Counter(), collections.defaultdict(set)
            for line in lines:
                if line["set"] != name or line["level"] not in wanted:
                    continue
                count["lines"] += 1
                i = line["id"]
                known = {h[1]["value"]: h for h in blocks.get((name, i), []) if h[1]["kind"] == "change"}
                found = [known[line["after"]]] if line["after"] in known else [known[a] for a in line["parts"] if a in known]
                if not found or (line["after"] not in known and len(found) < len(line["parts"])):
                    count["unjudged"] += 1
                    continue
                said = [h[2] for h in found]
                verdict = next((v for v in ("harm", "taste", "either") if v in said), "ok")
                count[verdict] += 1
                if verdict == "ok":
                    for n, (span, _) in enumerate(errors[name, i]):
                        if any(touch(s, span) for h in found for s in h[4]):
                            fixed[i].add(n)
            done = sum(map(len, fixed.values()))
            print("%s | %s | lines %d | right %d | wrong %d | taste %d | either %d | no verdict %d | errors fixed %d of %d = %.1f%% "
                  "| wrong/1000 words %.3f | taste/1000 %.3f | wrong per 100 blocks %.2f" % (
                      title, label, count["lines"], count["ok"], count["harm"], count["taste"], count["either"], count["unjudged"],
                      done, total, ratio(done, total, 100) if total else 0, ratio(count["harm"], words, 1000),
                      ratio(count["taste"], words, 1000), ratio(count["harm"], len(rows), 100)))


def report(work):
    final, third, blocks, errors = work.score()
    units, kinds = work.units(blocks, errors)
    out = ["## Readers", "", json.dumps(work.agreement, indent=1), ""]
    groups = [("Real documentation, both halves", ("open", "sealed")), ("Real documentation, open half", ("open",)),
              ("Real documentation, sealed half", ("sealed",)), ("Obvious errors, both halves", ("obvious-open", "obvious-sealed")),
              ("Obvious errors, open", ("obvious-open",)), ("Obvious errors, sealed", ("obvious-sealed",)),
              ("Correct sentences, both halves", ("correct-open", "correct-sealed")), ("Correct sentences, open", ("correct-open",)),
              ("Correct sentences, sealed", ("correct-sealed",))]
    scores = {"agreement": work.agreement, "groups": {}}
    for title, sets in groups:
        here = [u for (name, _), u in units.items() if name in sets]
        if not here:
            continue
        total = add(here)
        scores["groups"][title] = {("%s %s" % k if isinstance(k, tuple) else k): v for k, v in total.items()}
        out += ["## " + title, "", "%d units, %d blocks, %d words, %d errors (%d not misspellings)" %
                (len(here), total["blocks"], total["words"], total["errors"], total["errors_grammar"]), ""]
        if title.startswith("Correct"):
            rows = []
            for s in SYSTEMS:
                rows.append([NAMES[s], total[s, "harm"], total[s, "taste"], total[s, "ok"], "%d (%d right)" % (total[s, "flags"], total[s, "flags_ok"]),
                             show(here, lambda c, s=s: ratio(c[s, "harm"], c["blocks"], 100), 2),
                             show(here, lambda c, s=s: ratio(c[s, "alarmed"], c["blocks"], 100), 2)])
            out += table(["System", "Wrong", "Taste", "Right", "Flags", "Wrong per 100 sentences", "Sentences with a wrong or taste change or flag, per 100"], rows)
            continue
        rows = []
        for s in SYSTEMS:
            rows.append([NAMES[s], total[s, "fixed"],
                         show(here, lambda c, s=s: ratio(c[s, "fixed"], c["errors"], 100)),
                         show(here, lambda c, s=s: ratio(c[s, "fixed_grammar"], c["errors_grammar"], 100)),
                         show(here, lambda c, s=s: ratio(c[s, "fixed"], c["words"], 1000), 2),
                         show(here, lambda c, s=s: ratio(c[s, "harm"], c["words"], 1000), 2),
                         show(here, lambda c, s=s: ratio(c[s, "taste"], c["words"], 1000), 2),
                         show(here, lambda c, s=s: ratio(c[s, "ok"], c[s, "ok"] + c[s, "taste"] + c[s, "harm"], 100))])
        out += table(["System", "Errors fixed", "Share of errors %", "Share, no misspellings %", "Fixed per 1,000 words",
                      "Wrong per 1,000", "Taste per 1,000", "Worth showing %"], rows)
        rows = []
        for s in SYSTEMS:
            auto = total[s, "auto_ok"] + total[s, "auto_taste"] + total[s, "auto_harm"]
            if auto:
                rows.append([NAMES[s], "%d of %d" % (total[s, "auto_ok"], auto), total[s, "auto_harm"],
                             show(here, lambda c, s=s: ratio(c[s, "auto_ok"], c[s, "auto_ok"] + c[s, "auto_taste"] + c[s, "auto_harm"], 100)),
                             show(here, lambda c, s=s: ratio(c[s, "auto_fixed"], c["errors"], 100))])
        out += ["Change All", ""] + table(["System", "Right of judged", "Wrong", "Precision %", "Share of errors %"], rows)
        rows = [[NAMES[s], total[s, "flags"], total[s, "flags_ok"]] for s in SYSTEMS if total[s, "flags"]]
        out += ["Flags with no change", ""] + table(["System", "Flags", "Right"], rows)
        rows = []
        for name, a, b in (("Full pipeline less LanguageTool", "full", "lt"), ("Full pipeline less LanguageTool with n-grams", "full", "ltn"),
                           ("Full pipeline less Harper", "full", "harper"), ("Our checks less LanguageTool", "checks", "lt"),
                           ("Our checks less LanguageTool with n-grams", "checks", "ltn")):
            rows.append([name,
                         show(here, lambda c, a=a, b=b: ratio(c[a, "fixed"] - c[b, "fixed"], c["errors"], 100)),
                         show(here, lambda c, a=a, b=b: ratio(c[a, "fixed_grammar"] - c[b, "fixed_grammar"], c["errors_grammar"], 100)),
                         show(here, lambda c, a=a, b=b: ratio(c[a, "harm"] - c[b, "harm"], c["words"], 1000), 2)])
        out += ["Differences on the same resamples", ""] + table(["Pair", "Share of errors, points", "No misspellings, points", "Wrong per 1,000"], rows)
    out += ["## By kind", ""]
    for title, sets in (("Real documentation, both halves", ("open", "sealed")), ("Obvious errors, both halves", ("obvious-open", "obvious-sealed"))):
        total = collections.defaultdict(collections.Counter)
        for (name, kind), c in kinds.items():
            if name in sets:
                total[kind].update(c)
        rows = [[k, c["errors"]] + ["%d (%.0f%%)" % (c[s], ratio(c[s], c["errors"], 100)) for s in SYSTEMS]
                for k, c in sorted(total.items(), key=lambda kv: -kv[1]["errors"])]
        out += [title, ""] + table(["Kind", "Errors"] + [NAMES[s] for s in SYSTEMS], rows)
        scores[title + " kinds"] = {k: dict(c) for k, c in total.items()}
    miss = work.missed(blocks, errors, third)
    total = add(miss.values())
    missed_units = list(miss.values())
    words = sum(work.rows[name][i]["words"] for name in ("open", "sealed") for i in work.rows[name] if i in set(work.sample))
    out += ["## Proofread sample", "", "%d blocks, %d words" % (len(work.sample), words), "",
            json.dumps(dict(work.mark_counts, **total), indent=1), "",
            "Share of confirmed errors no system proposed: %s percent" % show(missed_units, lambda c: ratio(c["missed"], c["confirmed"], 100)), ""]
    scores["miss"] = dict(total)
    out += ["## Outside tools' findings dropped for falling in code or addresses", "", json.dumps(work.stats), ""]
    with open(os.path.join(work.folder, "report-tables.md"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(out))
    with open(os.path.join(work.folder, "scores.json"), "w", encoding="utf-8") as f:
        json.dump(scores, f, indent=1)
    print("written", work.agreement)


if __name__ == "__main__":
    work = Work(sys.argv[1])
    if sys.argv[2] == "key":
        key(work, sys.argv[3])
    elif sys.argv[2] == "levels":
        for held, name in (("fitted", "fix-lines.jsonl"), ("held out by project", "fix-lines-heldout.jsonl")):
            print("== " + held)
            levels(work, os.path.join(work.folder, name))
    elif sys.argv[2] == "third":
        work.write_third()
    else:
        report(work)
