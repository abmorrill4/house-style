"""Pools every system's proposals on the large sets for blind readers (docs/testing/GRAMMAR.md, "Large sets").

    python -I -X utf8 pool.py <work folder>

The work folder holds sets/<set>/inputs.jsonl and runs/<set>/<system>.jsonl. Writes judge/pool.json (who proposed what,
never shown to a reader) and judge/shard-NNN.txt (the block before and after, shuffled, naming no system).
"""
import glob, hashlib, json, os, re, sys

SYSTEMS = ("harper", "lt", "ltn", "checks", "full")
OUTSIDE = ("harper", "lt", "ltn")
SHARD = 650
ELEMENT = {"p": "paragraph", "li": "list item", "td": "table cell", "th": "table cell", "dd": "definition", "caption": "caption"}
SUGGESTION = re.compile("^(Replace with: |Insert |Remove error)(?:\u201c(.*)\u201d)?$", re.S)


def lines(path):
    with open(path, encoding="utf-8-sig") as f:
        return [json.loads(l) for l in f if l.strip()]


def stable(*parts):
    return hashlib.sha256("\x00".join(parts).encode("utf-8")).hexdigest()


def protected(row):
    for token in row["protected"]:
        at = row["input"].find(token)
        while at >= 0:
            yield at, at + len(token)
            at = row["input"].find(token, at + 1)


def apply(text, lint):
    m = SUGGESTION.match(lint["suggestion"])
    kind, x = m.group(1), m.group(2) or ""
    if kind.startswith("Replace"):
        return text[:lint["start"]] + x + text[lint["end"]:]
    if kind.startswith("Insert"):
        return text[:lint["end"]] + x + text[lint["end"]:]
    return text[:lint["start"]] + text[lint["end"]:]


def bounds(a, b):
    """Where a changed: the text outside the common start and end."""
    head = 0
    while head < min(len(a), len(b)) and a[head] == b[head]:
        head += 1
    tail = 0
    while tail < min(len(a), len(b)) - head and a[-1 - tail] == b[-1 - tail]:
        tail += 1
    return head, len(a) - tail, len(b) - tail


def cut(text, start, end):
    start, end = max(0, start - 160), min(len(text), end + 160)
    return ("..." if start else "") + text[start:end].replace("\n", " ") + ("..." if end < len(text) else "")


def main(work):
    items, stats = {}, {}
    for folder in sorted(glob.glob(os.path.join(work, "sets", "*"))):
        name = os.path.basename(folder)
        rows = {r["id"]: r for r in lines(os.path.join(folder, "inputs.jsonl"))}
        for system in SYSTEMS:
            path = os.path.join(work, "runs", name, system + ".jsonl")
            if not os.path.exists(path):
                # Pooled in turns: what is not measured yet joins in a later run.
                print("not yet:", name, system)
                continue
            answers = lines(path)
            if len(answers) != len(rows):
                raise SystemExit("%s has %d of %d blocks" % (path, len(answers), len(rows)))
            dropped = 0
            for answer in answers:
                row = rows[answer["id"]]
                text = row["input"]
                proposals = []
                if system in OUTSIDE:
                    code = list(protected(row))
                    for lint in answer["lints"]:
                        # An outside tool is given the benefit of not being asked about code and addresses.
                        if any(lint["start"] < b and max(lint["end"], lint["start"] + 1) > a for a, b in code):
                            dropped += 1
                        elif lint["suggestion"] is None:
                            proposals.append(("flag", "%d:%d" % (lint["start"], lint["end"]), False))
                        else:
                            after = apply(text, lint)
                            if after != text:
                                proposals.append(("change", after, False))
                else:
                    proposals = [("change", p["after"], p["auto"]) for p in answer["proposals"]]
                for kind, value, auto in proposals:
                    key = stable(name, answer["id"], kind, value)[:20]
                    item = items.get(key)
                    if item is None:
                        item = items[key] = {"set": name, "id": answer["id"], "project": row["project"], "kind": kind, "value": value,
                                             "by": {}, "known": "ok" if value in row.get("want", []) else None}
                    item["by"][system] = item["by"].get(system, False) or auto
            stats[name + "/" + system] = {"inProtected": dropped}
    judge = os.path.join(work, "judge")
    os.makedirs(judge, exist_ok=True)
    # Shards already given to readers stay as they are; only proposals new since then get new ones.
    pooled = os.path.join(judge, "pool.json")
    before = []
    if os.path.exists(pooled):
        with open(pooled, encoding="utf-8") as f:
            before = json.load(f)["shards"]
    given = {k for shard in before for k in shard}
    order = sorted((k for k, v in items.items() if not v["known"] and k not in given), key=lambda k: stable("order", k))
    inputs = {os.path.basename(f): {r["id"]: r for r in lines(os.path.join(f, "inputs.jsonl"))} for f in glob.glob(os.path.join(work, "sets", "*"))}
    shards = [order[i:i + SHARD] for i in range(0, len(order), SHARD)]
    for n, shard in enumerate(shards, len(before)):
        with open(os.path.join(judge, "shard-%03d.txt" % n), "w", encoding="utf-8", newline="\n") as f:
            for i, key in enumerate(shard):
                item = items[key]
                row = inputs[item["set"]][item["id"]]
                element = ELEMENT.get(row["element"], "heading")
                text = row["input"]
                if item["kind"] == "flag":
                    a, b = (int(x) for x in item["value"].split(":"))
                    f.write("%d [%s]\nFLAGGED: %s\n\n" % (i, element, cut(text[:a] + "\u27e6" + text[a:b] + "\u27e7" + text[b:], a, b + 2)))
                else:
                    head, old, new = bounds(text, item["value"])
                    f.write("%d [%s]\nBEFORE: %s\nAFTER: %s\n\n" % (i, element, cut(text, head, old), cut(item["value"], head, new)))
    with open(os.path.join(judge, "pool.json"), "w", encoding="utf-8") as f:
        json.dump({"items": items, "shards": before + shards, "stats": stats}, f)
    print(len(items), "distinct proposals,", len(order), "to judge in", len(shards), "shards")
    for system in SYSTEMS:
        print(system, sum(system in v["by"] for v in items.values()))


if __name__ == "__main__":
    main(sys.argv[1])
