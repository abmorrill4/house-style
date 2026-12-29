import json, os, re
ROOT = os.environ["HS_LARGE"]
REPO = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", "..", "tests", "grammar")
MARK = re.compile(r"\[\[([a-z-]+)\|(.*?)\|(.*?)\]\]")
for name in ("obvious-open", "obvious-sealed", "correct-open", "correct-sealed"):
    os.makedirs(os.path.join(ROOT, "sets", name), exist_ok=True)
    os.makedirs(os.path.join(ROOT, "runs", name), exist_ok=True)
    rows = [json.loads(l) for l in open(os.path.join(REPO, "heldout-%s.jsonl" % name), encoding="utf-8")]
    with open(os.path.join(ROOT, "sets", name, "passages.jsonl"), "w", encoding="utf-8", newline="\n") as f:
        for r in rows:
            f.write(json.dumps(r, ensure_ascii=False) + "\n")
    with open(os.path.join(ROOT, "sets", name, "inputs.jsonl"), "w", encoding="utf-8", newline="\n") as f:
        for r in rows:
            t = MARK.sub(lambda m: m.group(2), r["text"])
            marks = MARK.findall(r["text"])
            want, kind = [], None
            if marks:
                kind = marks[0][0]
                want = [MARK.sub(lambda m: a, r["text"]) for a in marks[0][2].split("~")]
            f.write(json.dumps({"id": r["id"], "project": r["id"], "element": r["element"], "input": t, "words": len(t.split()), "protected": [],
                                "kind": kind, "want": want}, ensure_ascii=False) + "\n")
