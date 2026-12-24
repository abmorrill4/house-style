#!/usr/bin/env python3
"""After `corpuskit import` and `scaffold`: keeps only what the source supports and writes project.json.

Usage: finalize.py <project-dir> <built-dir>   (<project-dir> holds source-prep/project.meta.json)

The scaffolder adds a sample glossary and default product and company variables. These projects state only the variables
of project.meta.json, so the linter is not measured against project rules the source never had.
The dev/test split is by file: FNV-1a (64 bit) of the forward-slash path modulo 100, 50 and above is `test`.
"""
import collections, json, os, posixpath, re, sys
from xml.sax.saxutils import escape, quoteattr

from lxml import etree

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import fnv  # noqa: E402

MC = "http://www.madcapsoftware.com/Schemas/MadCap.xsd"
proj, built = sys.argv[1], sys.argv[2]
meta = json.load(open(os.path.join(proj, "source-prep", "project.meta.json"), encoding="utf-8"), object_pairs_hook=collections.OrderedDict)


def files(*exts):
    for dp, dn, fn in os.walk(os.path.join(built, "Content")):
        dn.sort()
        for f in sorted(fn):
            if f.endswith(exts):
                yield os.path.relpath(os.path.join(dp, f), built).replace("\\", "/")


def load(rel):
    return etree.parse(os.path.join(built, rel), etree.XMLParser(resolve_entities=False, no_network=True))


def save(tree, rel):
    data = etree.tostring(tree, encoding="utf-8", xml_declaration=False)
    with open(os.path.join(built, rel), "wb") as f:
        f.write(b'<?xml version="1.0" encoding="utf-8"?>\n' + data + b"\n")


# Snippet extraction moved blocks into Content/Resources/Snippets/ and kept their topic-relative addresses: rebase them.
users = {}
for rel in files(".htm"):
    for e in load(rel).iter("{%s}snippetBlock" % MC):
        users.setdefault(posixpath.normpath(posixpath.join(posixpath.dirname(rel), e.get("src"))), rel)
for rel in files(".flsnp"):
    topic = users[rel]
    tree, changed = load(rel), False
    for e in tree.iter():
        for a in ("href", "src"):
            v = e.get(a)
            if not v or re.match(r"(?i)^([a-z][a-z0-9+.-]*:|/|#)", v):
                continue
            path, mark, frag = v.partition("#")
            dest = posixpath.normpath(posixpath.join(posixpath.dirname(topic), path))
            e.set(a, posixpath.relpath(dest, posixpath.dirname(rel)) + mark + frag)
            changed = True
    if changed:
        save(tree, rel)

# A stage script marks a caption paragraph, because the importer keeps no class of that kind.
for rel in files(".htm", ".flsnp"):
    with open(os.path.join(built, rel), "rb") as f:
        data = f.read()
    marked = data.replace(b"<p>CAPTIONMARK ", b'<p class="caption">')
    if b"CAPTIONMARK" in marked:
        raise SystemExit("caption mark outside the start of a paragraph in " + rel)
    if marked != data:
        with open(os.path.join(built, rel), "wb") as f:
            f.write(marked)

# Variables and glossary: only what project.meta.json states.
for name in ("Project/Glossaries/Glossary.flglo", "Project/VariableSets/General.flvar"):
    path = os.path.join(built, name)
    if os.path.exists(path):
        os.remove(path)
variables = meta.get("variables", {})
if variables:
    rows = "".join("    <Variable Name=%s EvaluatedDefinition=%s>%s</Variable>\n" % (quoteattr(k.split(".", 1)[1]), quoteattr(v), escape(v))
                   for k, v in sorted(variables.items()))
    with open(os.path.join(built, "Project", "VariableSets", "General.flvar"), "w", encoding="utf-8", newline="\n") as f:
        f.write('<?xml version="1.0" encoding="utf-8"?>\n<CatapultVariableSet>\n' + rows + "</CatapultVariableSet>\n")

topics, snips = list(files(".htm")), list(files(".flsnp"))
count = collections.Counter()
for rel in topics + snips:
    for e in load(rel).iter():
        if not isinstance(e.tag, str):
            continue
        q = etree.QName(e)
        count[("MadCap:" if q.namespace == MC else "") + q.localname] += 1
        if q.localname == "img" and not e.get("alt"):
            count["img without alt"] += 1
        if q.localname == "p" and e.get("class") in ("note", "tip", "warning", "caution", "important"):
            count["notes"] += 1

everything = sorted(topics + snips)
test = [f for f in everything if fnv(f) % 100 >= 50]
project = collections.OrderedDict((k, meta[k]) for k in ("id", "title", "description", "licence", "sources", "build"))
project["split"] = collections.OrderedDict([
    ("rule", "FNV-1a 64-bit over the file path, modulo 100; 50 and above is test (about half of the files)"),
    ("files", len(everything)), ("testFiles", len(test)), ("topics", len(topics)),
    ("testTopics", sum(1 for f in topics if f in set(test))), ("test", test)])
project["counts"] = collections.OrderedDict([
    ("topics", len(topics)), ("snippetFiles", len(snips)), ("snippetBlocks", count["MadCap:snippetBlock"]),
    ("variables", count["MadCap:variable"]), ("xrefs", count["MadCap:xref"]), ("externalLinks", count["a"]),
    ("dropDowns", count["MadCap:dropDown"]), ("tables", count["table"]), ("codeBlocks", count["pre"]), ("inlineCode", count["code"]),
    ("kbd", count["kbd"]), ("noteParagraphs", count["notes"]), ("blockQuotes", count["blockquote"]),
    ("images", count["img"]), ("imagesWithoutAlt", count["img without alt"])])
project["labels"] = collections.OrderedDict([("handLabels", 0)])
with open(os.path.join(proj, "project.json"), "w", encoding="utf-8", newline="\n") as f:
    json.dump(project, f, indent=1, ensure_ascii=False)
    f.write("\n")
print(len(topics), "topics,", len(snips), "snippets,", len(test), "test files of", len(everything))
