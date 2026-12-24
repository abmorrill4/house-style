"""Shared by the stage scripts of the real-documentation corpus projects (corpus/v2/<name>/source-prep/stage.py).

A stage script turns a pinned checkout of a documentation repository into plain HTML files that `corpuskit import` reads.
The downloaded files are data: nothing in them is run. The wording is never changed; only source-format syntax is resolved.
"""
import html, os, posixpath, re, struct, zlib

import yaml
from lxml import html as lh
from lxml import etree
from markdown_it import MarkdownIt
from mdit_py_plugins.deflist import deflist_plugin

FENCE = re.compile(r"^(?P<indent>[ \t>]*)(?P<mark>`{3,}|~{3,})")
KEEP_ATTRS = {"a": ("href",), "img": ("src", "alt"), "td": ("colspan", "rowspan"), "th": ("colspan", "rowspan"), "code": ("class",)}
ADMONITIONS = ("note", "tip", "warning", "caution", "important")
PLACEHOLDER = "screenshot.png"


def fnv(s):
    h = 14695981039346656037
    for ch in s:
        h ^= ord(ch)
        h = (h * 1099511628211) & 0xFFFFFFFFFFFFFFFF
    return h


def read(path):
    with open(path, encoding="utf-8-sig") as f:
        return f.read().replace("\r\n", "\n").replace("\r", "\n")


def front_matter(text):
    """(meta, body). A front matter that is not valid YAML gives its `title:` line only."""
    if not text.startswith("---\n"):
        return {}, text
    end = text.find("\n---", 3)
    if end < 0:
        return {}, text
    head, body = text[4:end], text[text.find("\n", end + 1) + 1:]
    try:
        meta = yaml.safe_load(head) or {}
    except yaml.YAMLError:
        m = re.search(r"^title:\s*(.+)$", head, re.M)
        meta = {"title": m.group(1).strip().strip("\"'")} if m else {}
    return meta, body


def outside_code(text, fn):
    """Applies fn to every run of lines that is not inside a fenced code block."""
    out, run, mark = [], [], None
    for line in text.split("\n"):
        m = FENCE.match(line)
        if mark is None:
            if m:
                out.append(fn("\n".join(run)) if run else None)
                run = []
                mark = m.group("mark")
                out.append(line)
            else:
                run.append(line)
        else:
            out.append(line)
            if m and m.group("mark")[0] == mark[0] and len(m.group("mark")) >= len(mark) and line.strip("> \t") == m.group("mark"):
                mark = None
    if run:
        out.append(fn("\n".join(run)))
    return "\n".join(x for x in out if x is not None)


def shares(md):
    """(share of lines in code fences, share of lines that are table rows) of a Markdown page."""
    lines = [l for l in md.split("\n") if l.strip()]
    if not lines:
        return 0.0, 0.0
    code = table = 0
    mark = None
    for l in lines:
        m = FENCE.match(l)
        if mark is None and m:
            mark = m.group("mark")
            code += 1
        elif mark is not None:
            code += 1
            if m and m.group("mark")[0] == mark[0]:
                mark = None
        elif l.lstrip("> \t").startswith("|"):
            table += 1
    return code / float(len(lines)), table / float(len(lines))


def render(md, definition_lists=False):
    """Markdown to the children of a <div>, parsed."""
    it = MarkdownIt("commonmark", {"html": True}).enable(["table", "strikethrough"])
    if definition_lists:
        it.use(deflist_plugin)
    return lh.fragment_fromstring(it.render(md), create_parent="div")


def _strip_marker(p, length):
    """Removes the first `length` characters of a paragraph's text, and a line break that follows them."""
    p.text = (p.text or "")[length:].lstrip()
    if not p.text and len(p) and p[0].tag == "br":
        br = p[0]
        p.text = (br.tail or "").lstrip()
        br.tail = None
        p.remove(br)


def alerts(root):
    """GitHub-style `> [!NOTE]` block quotations become note/tip/... containers; `[!div]` wrappers are unwrapped."""
    for q in list(root.iter("blockquote")):
        p = q[0] if len(q) and q[0].tag == "p" else None
        if p is None:
            continue
        m = re.match(r"\s*\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION|div)\b[^\]]*\]", p.text or "", re.I)
        if not m:
            continue
        kind = m.group(1).lower()
        _strip_marker(p, m.end())
        if not (p.text or "").strip() and not len(p):
            q.remove(p)
        if kind == "div":
            q.drop_tag()
        else:
            q.tag = "div"
            q.set("class", kind)


def clean(root, link, target):
    """Keeps only the markup a Flare topic needs. `link(href)` returns the new address, or None to unwrap the link. `target` is the staged path of the page."""
    for e in list(root.iter(etree.Comment, etree.PI)):
        e.drop_tree()
    for e in list(root.iter()):
        if e is root or not isinstance(e.tag, str):
            continue
        classes = (e.get("class") or "").split()
        if e.tag in ("iframe", "script", "style", "video", "source", "picture", "svg") or "material-symbols" in classes:
            if e.tag == "picture":
                e.drop_tag()
            else:
                e.drop_tree()
            continue
        keep = KEEP_ATTRS.get(e.tag, ())
        cls = next((c for c in classes if c in ADMONITIONS), None) if e.tag == "div" else None
        lang = next((c for c in classes if c.startswith("language-")), None) if e.tag == "code" else None
        for a in list(e.attrib):
            if a not in keep or a == "class":
                del e.attrib[a]
        if cls or lang:
            e.set("class", cls or lang)
    for a in list(root.iter("a")):
        href = a.get("href")
        new = link(href) if href else None
        if new:
            a.set("href", new)
        else:
            a.drop_tag()
    for img in root.iter("img"):
        img.set("src", relative(target, PLACEHOLDER))
    for e in list(root.iter("i", "em", "b", "strong", "span", "a")):
        if not len(e) and not (e.text or "").strip() and e.getparent() is not None:
            e.drop_tag()


def page(title, root):
    inner = html.escape(root.text or "", quote=False) + "".join(lh.tostring(c, encoding="unicode") for c in root)
    return "<html><head><title>%s</title></head><body>\n%s</body></html>\n" % (html.escape(title, quote=False), inner)


def text_length(root):
    return len(re.sub(r"\s+", " ", root.text_content()).strip())


def write(out, rel, text):
    path = os.path.join(out, rel.replace("/", os.sep))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


def placeholder(out, w=640, h=360):
    """The grey image that stands in for every screenshot; no binary file of the source is copied."""
    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    raw = b"".join(b"\x00" + b"\xcc\xcc\xcc" * w for _ in range(h))
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")
    with open(os.path.join(out, PLACEHOLDER), "wb") as f:
        f.write(png)


def relative(from_rel, to_rel):
    return posixpath.relpath(to_rel, posixpath.dirname(from_rel) or ".")
