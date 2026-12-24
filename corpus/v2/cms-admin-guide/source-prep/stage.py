#!/usr/bin/env python3
"""Stages pages of the Grav 1.7 documentation (classic Admin Panel) for `corpuskit import`.  Usage: stage.py <checkout> <out>

Selection rule: every doc.md and chapter.md under pages/17 in 05.admin-panel, 01.basics, 02.content, 11.troubleshooting
and 13.security whose converted text is at least 500 characters and whose Markdown is at most 40% table rows (80% in
05.admin-panel, whose pages are kept) and 60% code lines.
"""
import os, posixpath, re, sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", "..", "scripts", "corpus-sources"))
import common as c  # noqa: E402

SECTIONS = [("05.admin-panel", "admin-panel"), ("01.basics", "basics"), ("02.content", "content"),
            ("11.troubleshooting", "troubleshooting"), ("13.security", "security")]
SITE = "https://learn.getgrav.org"

src, out = sys.argv[1], sys.argv[2]
docs = os.path.join(src, "pages", "17")


def codesh(md):
    """[codesh=lang ...] blocks become fenced code, one line forms become inline code."""
    md = re.sub(r"\[codesh(?=[=\s\]])(?:=[\w-]+)?[^\]\n]*\][ \t]*([^\n]*?)[ \t]*\[/codesh\]", lambda m: "`%s`" % m.group(1), md)

    def block(m):
        indent, lang, body = m.group(1), m.group(2) or "", m.group(3)
        return "%s~~~~~%s\n%s\n%s~~~~~" % (indent, "" if lang == "txt" else lang, body.strip("\n"), indent)

    md = re.sub(r"(?ms)^([ \t>]*)\[codesh(?=[=\s\]])(?:=([\w-]+))?[^\]\n]*\][ \t]*\n(.*?)\n[ \t>]*\[/codesh\][ \t]*$", block, md)
    return md


def shortcodes(md):
    md = re.sub(r"<!--.*?-->", "", md, flags=re.S)
    md = re.sub(r"(?m)^[ \t]*===[ \t]*$", "", md)                                       # summary separator
    md = re.sub(r"(?m)^[ \t]*\[/?(codesh-group|div|columns|version|raw)\b[^\]\n]*\][ \t]*$", "", md)
    md = re.sub(r"\[/?(raw|version|size)\b[^\]\n]*\]", "", md)
    md = re.sub(r"\[svg-icon[^\]\n]*\](.*?\[/svg-icon\])?", "", md)
    md = re.sub(r"\[plugin:youtube\]\([^)\n]*\)", "", md)
    md = re.sub(r'<i class="fa[^"]*"></i>\s*', "", md)
    return md


def load(path):
    meta, body = c.front_matter(c.read(path))
    return meta, c.outside_code(codesh(body), shortcodes)


def slug(part):
    return re.sub(r"^\d+\.", "", part)


chosen = []
for folder, section in SECTIONS:
    for dp, dn, fn in os.walk(os.path.join(docs, folder)):
        dn.sort()
        for f in sorted(fn):
            if f not in ("doc.md", "chapter.md"):
                continue
            parts = os.path.relpath(dp, docs).replace("\\", "/").split("/")
            route = "/17/" + "/".join(slug(p) for p in parts)
            name = "-".join(slug(p) for p in parts[1:]) or "about"
            meta, md = load(os.path.join(dp, f))
            code, table = c.shares(md)
            length = c.text_length(c.render(md))
            if length >= 500 and code <= 0.60 and table <= (0.80 if section == "admin-panel" else 0.40):
                chosen.append((route, "%s/%s.html" % (section, name), meta, md))
            else:
                print("skipped %s (text %d, code %.2f, table %.2f)" % (route, length, code, table))

by_route = {route: target for route, target, _, _ in chosen}


def linker(route, target):
    def link(href):
        if re.match(r"(?i)^(https?:|mailto:|tel:)", href):
            return href
        path, _, frag = href.partition("#")
        frag = "#" + frag if frag else ""
        path = path.split("?")[0]
        if not path:
            return SITE + route + frag
        parts = [slug(p) for p in path.split("/")]
        path = "/".join(parts)
        if path.startswith("/"):
            path = path if path.startswith("/17/") else "/17" + path
        else:
            path = posixpath.join(route, path)
        path = posixpath.normpath(path)
        if path in by_route:
            return c.relative(target, by_route[path]) + frag
        return SITE + path + frag
    return link


os.makedirs(out, exist_ok=True)
c.placeholder(out)
for route, target, meta, md in chosen:
    root = c.render(md)
    c.alerts(root)
    c.clean(root, linker(route, target), target)
    title = str(meta["title"]).strip()
    if root.find("h1") is None:
        h1 = c.etree.Element("h1")
        h1.text = title
        root.insert(0, h1)
        h1.tail, root.text = root.text, None
    c.write(out, target, c.page(title, root))
print("staged", len(chosen), "topics")
