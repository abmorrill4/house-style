#!/usr/bin/env python3
"""Stages the Business Central pages for `corpuskit import`.  Usage: stage.py <checkout> <out>

Selection rule: top-level .md files of business-central/ that have a title, an `ms.topic`, 2,000 to 16,000 characters of
Markdown, at most 35% table rows and 40% code lines, and a name without TOC, releasewave or whatsnew. The pages are
grouped by ms.topic and each group gives its quota, in the order of the FNV-1a hash of the file name.
"""
import os, posixpath, re, sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", "..", "scripts", "corpus-sources"))
import common as c  # noqa: E402

GROUPS = [("procedure", 40, ("how-to", "best-practice")),
          ("concept", 20, ("concept-article", "overview", "get-started", "article")),
          ("reference", 8, ("reference",)),
          ("faq and troubleshooting", 10, ("faq", "troubleshooting", "troubleshooting-general"))]
AREAS = ("across", "admin", "bi", "design", "finance", "inventory", "marketing", "production", "projects",
         "purchasing", "receivables", "sales", "service", "setup", "ui", "warehouse", "payables", "assembly", "fa")
SITE = "https://learn.microsoft.com"
DOCS = SITE + "/dynamics365/business-central/"
TOKEN = "PRODSHORTTOKEN"          # becomes the General.ProductName variable, where the source includes prod_short
INCLUDE = re.compile(r"\[!INCLUDE\s*\[[^\]]*\]\s*\(([^)\s]+)\)\s*\]", re.I)

src, out = sys.argv[1], sys.argv[2]
top = os.path.join(src, "business-central")


def expand(text, base, depth=0):
    """Puts the text of each [!INCLUDE] in its place. A file on a line of its own keeps the line's indent and quote marks."""
    def include(rel):
        if rel.startswith("~/"):        # a file of another repository (the preview banner), not part of this source
            print("include not in this repository:", rel)
            return ""
        path = os.path.normpath(os.path.join(base, rel.split("#")[0]))
        if depth > 6 or not path.startswith(os.path.normpath(top)) or not os.path.isfile(path):
            raise SystemExit("cannot include " + rel)
        if os.path.basename(path).lower() == "prod_short.md":
            return TOKEN
        body = c.front_matter(c.read(path))[1]
        body = re.sub(r"<!--.*?-->", "", body, flags=re.S).strip("\n")
        return expand(body, os.path.dirname(path), depth + 1)

    lines = []
    for line in text.split("\n"):
        alone = re.match(r"^([ \t>]*)" + INCLUDE.pattern + r"\s*$", line, re.I)
        if alone:
            prefix = alone.group(1)
            lines += [(prefix + l).rstrip() for l in include(alone.group(2)).split("\n")]
        else:
            lines.append(INCLUDE.sub(lambda m: re.sub(r"\s*\n\s*", " ", include(m.group(1)).strip()), line))
    return "\n".join(lines)


def directives(md):
    """:::image becomes an image with its alt text; layout markers go."""
    md = re.sub(r"<!--.*?-->", "", md, flags=re.S)

    def image(m):
        alt = re.search(r'alt-text="([^"]*)"', m.group(1))
        return "![%s](image.png)" % (alt.group(1).replace("[", "(").replace("]", ")") if alt else "")

    md = re.sub(r"(?im)^[ \t>]*\[!VIDEO[^\]\n]*\][ \t]*$", "", md)                 # an embedded player
    md = re.sub(r":::image\s+([^\n]*?):::(?:(?:(?!:::).)*?:::image-end:::)?", image, md, flags=re.S)
    return re.sub(r"(?m)^[ \t>]*:::\s*(row|column|column-end|row-end|zone|zone-end|moniker|moniker-end)\b[^\n]*$", "", md)


def load(name):
    meta, body = c.front_matter(c.read(os.path.join(top, name)))
    return meta, c.outside_code(expand(body, top), directives)


pool = {g[0]: [] for g in GROUPS}
for name in sorted(os.listdir(top)):
    if not name.endswith(".md") or re.search(r"(?i)toc|releasewave|whatsnew|whats-new", name):
        continue
    meta, body = c.front_matter(c.read(os.path.join(top, name)))
    kind = str(meta.get("ms.topic", "")).strip()
    group = next((g[0] for g in GROUPS if kind in g[2]), None)
    code, table = c.shares(body)
    if group and meta.get("title") and 2000 <= len(body) <= 16000 and table <= 0.35 and code <= 0.40:
        pool[group].append(name)

chosen = []
for group, quota, _ in GROUPS:
    take = sorted(pool[group], key=c.fnv)[:quota]
    print(group, len(take), "of", len(pool[group]), "eligible")
    chosen += take

staged = {}
for name in chosen:
    stem = name[:-3]
    area = stem.split("-")[0].lower()
    staged[name.lower()] = "%s/%s.html" % (area if area in AREAS else "general", stem)


def linker(rel):
    def link(href):
        if re.match(r"(?i)^(https?:|mailto:|tel:)", href):
            return href
        if href.startswith("//"):
            return "https:" + href
        if href.startswith("/"):
            return SITE + href
        path, _, frag = href.partition("#")
        frag = "#" + frag if frag else ""
        if not path:
            return DOCS + rel.split("/")[-1][:-5] + frag
        target = posixpath.normpath(path)
        if target.lower() in staged:
            return c.relative(rel, staged[target.lower()]) + frag
        target = re.sub(r"\.(md|yml)$", "", target)
        return (SITE + "/dynamics365/" if target.startswith("../") else DOCS) + re.sub(r"^(\.\./)+", "", target) + frag
    return link


os.makedirs(out, exist_ok=True)
c.placeholder(out)
for name in chosen:
    meta, md = load(name)
    rel = staged[name.lower()]
    root = c.render(md)
    c.alerts(root)
    c.clean(root, linker(rel), rel)
    h1 = root.find("h1")
    title = h1.text_content().strip() if h1 is not None else str(meta["title"])
    c.write(out, rel, c.page(title.replace(TOKEN, "Business Central"), root))
print("staged", len(chosen), "topics")
