#!/usr/bin/env python3
"""Stages the Flutter tools, install and related pages for `corpuskit import`.  Usage: stage.py <checkout> <out>

Selection rule: every .md page under tools/, install/, testing/, deployment/, packages-and-plugins/ and every
platform-integration/*/setup.md of sites/docs/src/content, without the DevTools release notes, whose converted text is at
least 600 characters and whose Markdown is at most 40% table rows and 55% code lines.
"""
import glob, html, os, posixpath, re, sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "..", "..", "scripts", "corpus-sources"))
import common as c  # noqa: E402
import yaml  # noqa: E402

PATTERNS = ["tools/**/*.md", "install/**/*.md", "testing/**/*.md", "deployment/**/*.md", "packages-and-plugins/**/*.md",
            "platform-integration/*/setup.md"]
SITE = "https://docs.flutter.dev"

src, out = sys.argv[1], sys.argv[2]
base = os.path.join(src, "sites", "docs", "src")
content = os.path.join(base, "content")
includes = os.path.join(base, "_includes")
site = yaml.safe_load(c.read(os.path.join(base, "data", "site.yml")))


def variable(m):
    value = site
    for key in m.group(1).split("."):
        if not isinstance(value, dict) or key not in value:
            raise SystemExit("unknown site value " + m.group(1))
        value = value[key]
    return str(value)


def liquid(text, raw, depth=0):
    """Resolves the Liquid the pages use. {% raw %} runs are set aside in `raw` and put back after conversion."""
    def keep(m):
        raw.append(m.group(1))
        return "RAWMARK%dEND" % (len(raw) - 1)

    text = re.sub(r"\{%-?\s*raw\s*-?%\}(.*?)\{%-?\s*endraw\s*-?%\}", keep, text, flags=re.S)
    text = re.sub(r"\{%-?\s*comment\s*-?%\}.*?\{%-?\s*endcomment\s*-?%\}", "", text, flags=re.S)
    # The only condition in these pages' includes tests a parameter that no page passes, so its block is not shown.
    text = re.sub(r"\{%-?\s*if\s+add\s*==\s*'launch'\s*-?%\}.*?\{%-?\s*endif\s*-?%\}", "", text, flags=re.S)

    def include(m):
        indent, path = m.group(1), os.path.normpath(os.path.join(includes, m.group(2)))
        if depth > 5 or not path.startswith(os.path.normpath(includes)) or not os.path.isfile(path):
            raise SystemExit("cannot include " + m.group(2))
        body = liquid(c.front_matter(c.read(path))[1].strip("\n"), raw, depth + 1)
        if path.endswith(".html"):      # one HTML block: a blank line would end it
            body = re.sub(r"\n\s*\n", "\n", body)
        return "\n".join((indent + l).rstrip() for l in body.split("\n"))

    tag = r"\{%-?\s*render\s+\"([^\"]+)\"[^%]*?-?%\}"
    text = re.sub(r"(?m)^([ \t]*)" + tag, include, text)
    text = re.sub(r"()" + tag, lambda m: include(m).strip(), text)      # inside a table cell
    return re.sub(r"\{\{\s*site\.([\w.-]+)\s*\}\}", variable, text)


def attr(tag, name):
    m = re.search(r'\b%s="([^"]*)"' % name, tag)
    return m.group(1) if m else None


def components(md):
    """Turns the site's components and kramdown marks into plain HTML, or drops what only the site's scripts draw."""
    md = re.sub(r"<!--.*?-->", "", md, flags=re.S)
    gone = r"<(FragmentTarget|OSSelector|ArchiveTable|DownloadLatestButton|Icon|YouTubeEmbed|DevToolsReleaseNotesIndex)\b[^>]*?(/>|>\s*</\1>|>)"
    md = re.sub(r"(?m)^[ \t]*" + gone + r"[ \t]*\n", "", md)    # with its line: a blank line would end an HTML block
    md = re.sub(gone, "", md)
    md = re.sub(r"(?m)^([ \t]*)<Tabs\b[^>]*>[ \t]*$|^[ \t]*</(Tabs|Tab)>[ \t]*$", "", md)
    md = re.sub(r"(?m)^([ \t]*)<Tab\b([^>]*)>[ \t]*$", lambda m: "\n%s**%s**\n" % (m.group(1), attr(m.group(2), "name") or ""), md)

    def card(m):
        indent, head, body = m.group(1), m.group(2), m.group(3)
        title, link = attr(head, "title") or "", attr(head, "link")
        label = "[%s](%s)" % (title, link) if link else "**%s**" % title
        return "\n%s%s\n\n%s\n" % (indent, label, "\n".join(indent + l.strip() for l in body.strip().split("\n")))

    md = re.sub(r"(?ms)^([ \t]*)<Card\b([^>]*)>(.*?)</Card>", card, md)

    def image(m):
        indent, head = m.group(1), m.group(2)
        caption = attr(head, "caption")
        alt = attr(head, "alt")
        if alt is None:     # as the site's dash_image.dart does, the caption as typed
            alt = caption or ""
        out = '%s<img src="image.png" alt="%s" />' % (indent, html.escape(alt))
        # The site shows the caption, as Markdown, under the image. finalize.py turns the mark into the class.
        return out + ("\n\n%sCAPTIONMARK %s\n" % (indent, caption) if caption else "")

    md = re.sub(r"(?m)^([ \t]*)<DashImage\b([^>]*?)/?>(?:\s*</DashImage>)?", image, md)
    if "<DashImage" in md:
        raise SystemExit("a DashImage that does not start its line")
    md = re.sub(r"<summary-card>|</summary-card>", "", md)
    # kramdown attribute lists, on a line of their own or after an element
    md = re.sub(r"(?m)^[ \t]*\{:[^}\n]*\}[ \t]*$", "", md)
    md = re.sub(r"[ \t]*\{:[^}\n]*\}", "", md)

    # :::note Title ... :::
    out_lines = []
    for line in md.split("\n"):
        m = re.match(r"^([ \t]*):::\s*([\w-]*)\s*(.*)$", line)
        if not m:
            out_lines.append(line)
        elif m.group(2):
            kind = {"tip": "tip", "warning": "warning", "important": "important"}.get(m.group(2), "note")
            out_lines += ["", '%s<div class="%s">' % (m.group(1), kind), ""]
            if m.group(3).strip():
                out_lines += ["%s**%s**" % (m.group(1), m.group(3).strip()), ""]
        else:
            out_lines += ["", m.group(1) + "</div>", ""]
    return "\n".join(out_lines)


def load(path):
    meta, body = c.front_matter(c.read(path))
    raw = []
    md = c.outside_code(liquid(body, raw), components)
    md = re.sub(r"RAWMARK(\d+)END", lambda m: raw[int(m.group(1))], md)
    # the site's code highlighting marks, [!text!], are not part of the sample
    lines, mark = [], None
    for line in md.split("\n"):
        f = c.FENCE.match(line)
        if mark is None and f:
            mark = f.group("mark")
        elif mark is not None and f and f.group("mark")[0] == mark[0]:
            mark = None
        elif mark is not None:
            line = re.sub(r"\[!|!\]", "", line)
        lines.append(line)
    return meta, "\n".join(lines)


def cards(root):
    """The site draws cards with divs and spans: a card's title becomes a paragraph, and a card that is one link
    becomes its title as the link, followed by its text."""
    def classes(e):
        return (e.get("class") or "").split() if isinstance(e.tag, str) else []

    for e in list(root.iter("span")):
        if "card-title" in classes(e) or "card-subtitle" in classes(e):
            e.tag = "p"
    for a in list(root.iter("a")):
        if "card" not in classes(a):
            continue
        title = next((e for e in a.iter() if "card-title" in classes(e)), None)
        if title is not None:
            link = c.etree.SubElement(title, "a", href=a.get("href"))
            link.text, title.text = " ".join(title.text_content().split()), None
            for child in list(title):
                if child is not link:
                    title.remove(child)
        a.drop_tag()


def bold_in_html(root):
    """Markdown inside a hand-written HTML list is left as typed by the converter; only **bold** occurs."""
    for e in list(root.iter()):
        if not isinstance(e.tag, str) or e.tag in ("code", "pre") or any(a.tag == "pre" for a in e.iterancestors()):
            continue
        m = re.search(r"\*\*(?=\S)([^*]+?)(?<=\S)\*\*", e.text or "")
        if m:
            strong = c.etree.Element("strong")
            strong.text, strong.tail = m.group(1), e.text[m.end():]
            e.text = e.text[:m.start()]
            e.insert(0, strong)


def route(rel):
    r = "/" + rel[:-3]
    return r[:-6] if r.endswith("/index") else r


def staged_path(rel):
    parts = rel[:-3].split("/")
    if parts[0] == "platform-integration":
        return "platform-setup/%s.html" % parts[1]
    return "/".join(parts) + ".html"


pages = sorted({os.path.relpath(p, content).replace("\\", "/") for pat in PATTERNS
                for p in glob.glob(os.path.join(content, *pat.split("/")), recursive=True)})
pages = [p for p in pages if "/release-notes/" not in p]

chosen = []
for rel in pages:
    meta, md = load(os.path.join(content, rel))
    code, table = c.shares(md)
    length = c.text_length(c.render(md, True))
    if length >= 600 and code <= 0.55 and table <= 0.40:
        chosen.append((rel, meta, md))
    else:
        print("skipped %s (text %d, code %.2f, table %.2f)" % (rel, length, code, table))

by_route = {route(rel): staged_path(rel) for rel, _, _ in chosen}


def linker(source, target):
    def link(href):
        if re.match(r"(?i)^(https?:|mailto:|tel:)", href):
            return href
        path, _, frag = href.partition("#")
        frag = "#" + frag if frag else ""
        if not path:
            return SITE + route(source) + frag
        absolute = posixpath.normpath(path if path.startswith("/") else posixpath.join(posixpath.dirname("/" + source), path))
        if absolute in by_route:
            return c.relative(target, by_route[absolute]) + frag
        return SITE + absolute + frag
    return link


os.makedirs(out, exist_ok=True)
c.placeholder(out)
for rel, meta, md in chosen:
    target = staged_path(rel)
    root = c.render(md, True)
    c.alerts(root)
    bold_in_html(root)
    cards(root)
    c.clean(root, linker(rel, target), target)
    title = str(meta["title"]).strip()
    if root.find("h1") is None:
        h1 = c.etree.Element("h1")
        h1.text = title
        root.insert(0, h1)
        h1.tail, root.text = root.text, None
    c.write(out, target, c.page(title, root))
print("staged", len(chosen), "topics")
