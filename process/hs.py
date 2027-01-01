#!/usr/bin/env python3
"""The House Style process tool. One file, Python's own library only. It changes nothing. It only adds lines to events.jsonl, beside the list.

  hs.py check  [--base origin/main] [--head HEAD] [--github api|FILE]   the pull request's record against its change
  hs.py merge  BRANCH --list work-map.csv --flare results.jsonl         check from main's own copy, plus what only the list knows
  hs.py plan   FILE [ITEM ...]                                          is a plan ready to build from
  hs.py next   --list work-map.csv --plans DIR --flare FILE [-n 3]      what can start now, and what holds up the rest
  hs.py brief  ITEM --list work-map.csv --plans DIR                     the whole brief for a builder
  hs.py order  --list work-map.csv                                      how far the work can run side by side
  hs.py watch  [--since COMMIT] [--list FILE] [--flare FILE] [--github api] [--json OUT]   what went wrong since the last look back
  hs.py numbers [--since COMMIT]                                        which checks missed, from the records. measure.py has the rest
  hs.py open-again                                                      after an urgent release: the command that brings the waiting work back
  hs.py waits  [--head HEAD]                                            how many fixed waits are left, and where
  hs.py note   ITEM stopped|passed on|used TEXT --list work-map.csv     what no commit shows: work dropped and why, or what a task used

Exit code 0: passed. 1: refused, with every reason. 2: couldn't check, which stops the step just like a refusal."""
import argparse, collections, csv, datetime as dt, json, os, re, subprocess, sys

RECORDS, LOG, BOOK = "process/records/", "process/log.md", "process/playbook.md"
KINDS = ("feature", "fix", "rework", "tests", "tooling", "dependency", "release", "revert")
CAUSES = ("lost its place", "wrong belief about Flare", "wrong about good text", "failure not handled", "window didn't fit",
          "structure flattened", "old copy used", "words say something else", "AI answer accepted", "path or limit not checked",
          "too slow", "missing or unclear", "test or tool fault")
LEVELS = ("design", "type", "build check", "test", "words", "nothing")                 # strongest first: what a fault changed
CATCHERS = ("plan", "cases", "ordinary tests", "look", "security look", "Flare after merge", "nightly Flare", "group trial", "release check", "nothing yet")
FOUND_BY = ("writer", "Arthur", "Flare", "look", "ordinary tests", "other work")
FIELDS = {"Piece", "Kind", "Playbook", "Plan", "Replanned", "Cases", "Case changed", "Compared", "Look", "Security look", "Flare", "Skipped", "Arthur", "Fault", "Reverts"}
NEEDED = ("Piece", "Kind", "Playbook", "Plan", "Cases", "Compared", "Security look", "Flare")
CAN_SKIP = {"cases", "compared", "flare", "prompt"}                                        # with a reason, and counted. Nothing else
ARTHURS = re.compile(r"^(src/FlareAI\.Core/Update/|src/FlareAI\.Flare/UpdateFlow|tools/FlareAI\.Updater/|installer/|scripts/(release|package\.ps1|install-plugin\.ps1|zip\.ps1)|\.github/(workflows/release\.yml|CODEOWNERS))", re.I)
RISKY_PATH = re.compile(r"^(src/FlareAI\.Core/(Update|Feedback|Settings)/|src/FlareAI\.Core/(SafePath|Paths)\.cs|src/FlareAI\.Core/Editing/SafeXml|src/FlareAI\.Core/Actions/(Git|Guide|Team)|tools/(FlareAI\.Updater|feedback-worker)/|installer/|scripts/(release|package|install-plugin|zip)|\.github/workflows/)", re.I)
HIS_PC = re.compile(r"^(tests/e2e/(vm\.ps1|Reuse\.ps1|vm/(?!.*\.Tests\.ps1)[^/]+\.(psm?1|vbs|cmd)$|media/[^/]+\.(mjs|js|py|ps1)$)|scripts/(live-runs|FlareApp)|\.claude/(hooks/|settings)|\.mcp\.json)|(^|/)\.gitattributes$", re.I)      # runs on Arthur’s PC beside his own things, or changes what a diff shows
RISKY_CODE = re.compile(r"Process\.Start|new Process\b|File\.(Write|Append|Create|Open)|\bfetch\(|\beval\(|\bcurl\b|\bwget\b|\bnpx\b|<Exec\b|PackageReference|\"(pre|post)?install\"|ProcessStartInfo|Start-Process|Invoke-Expression|\biex\b|WebRequest|WebClient|HttpClient|Invoke-RestMethod|TcpClient|Socket\(|DllImport|ProtectedData|Assembly\.Load|File\.(Delete|Move|Replace|Copy)|Directory\.(Delete|Move)|Registry|XslCompiled|XmlResolver|DtdProcessing|TypeNameHandling|child_process|\bexec(Sync|File)?\(|\bspawn\(|subprocess|os\.system", re.I)
CODE_FILE = (".cs", ".ps1", ".psm1", ".cmd", ".bat", ".sh", ".py", ".js", ".mjs", ".cjs", ".ts", ".vbs", ".yml", ".iss", ".csproj", ".props", ".targets", "package.json", ".mcp.json")
PICTURES = (".png", ".jpg", ".jpeg", ".gif", ".ico", ".webp", ".webm", ".mp4", ".mp3", ".wav", ".woff", ".woff2", ".pdf", ".docx", ".xlsx")
BINARY = (".dll", ".exe", ".msi", ".zip", ".nupkg")
SHARED_READING = re.compile(r"^(src/FlareAI\.Core/(Style|Editing|Nlp)/|styleguide/)")
SLEEP = re.compile(r"Start-Sleep|Thread\.Sleep|Threading\.Thread\]::Sleep|Task\.Delay|waitForTimeout|time\.sleep\(|\bPump\(null,|(^|[;&|{]|run:)\s*sleep\s+[\d$]|\bping\s+-n\s|\.WaitOne\(\d|Wait-Event\s.*-Timeout|setTimeout\(|\btimeout\s+/t", re.I)
SLEEP_OK = re.compile(r"(#|//)\s*(pacing|simulate|helper):\s*\S+")
SLEEP_WHERE = ("tests/", "tools/", "scripts/", "process/", "docs-site/scripts/", ".github/")
WEAKER = re.compile(r"\bSkip\s*=|\bif\s*\(true\)|Assert\.True\(true|Set-ItResult -(Skipped|Pending)|\b(It|Describe|Context)\b.*-(Skip|Pending)\b|\.skip\(|Compile Remove|^\+\s*#if\b|^\+\s*return;\s*$", re.M)
NO_CLASH = {"src/FlareAI.Flare/Plugin.cs", "src/FlareAI.Flare/Commands.cs", "tests/FlareAI.Core.Tests/UiVocabularyTests.cs", "docs/flare-api-notes.md"}
ANSWERS = "tests/e2e/probes/answers.json"               # what Flare said: {"S1-09": {"answer": "yes" | "no" | "couldnt-tell", …}}
PAID, NO_AI = "Paid AI allowed", "no paid AI"              # what a piece on the list waits for, and what a live test says that has no saved answer
PAID_CALL = re.compile(r"ANTHROPIC_API_KEY|HOUSESTYLE_TEST_BIFROST_KEY|OPENAI_API_KEY|GEMINI_API_KEY|(vm|release)\.ps1\b.*\s-(Live|Record)\b|\btrial\b.*--live\b", re.I)
NO_KEY = re.compile(r"_KEY\s*=\s*(\"none\"|'none'|\$null)\s*(;|$)")      # a made-up key, so that no real one is read
PROMPTS = "src/FlareAI.Core/Prompts/"
QUIET_HOURS, LOOK_BACK, BOOK_LINES, SKILL_LINES, GUIDE_WORDS = 3, 40, 130, 75, 1950
SHA = r"[0-9a-f]{7,40}"

class CantCheck(Exception): pass
R = collections.namedtuple("R", "rule text")            # one reason to refuse
def cant(why): raise CantCheck(why)

def full(ref): return "refs/remotes/" + ref if ref.startswith("origin/") else ref      # a tag of the same name would win
def run(*a): return subprocess.run(["git", "-c", "core.quotepath=off", "-c", "diff.noprefix=false", "-c", "diff.mnemonicPrefix=false", *map(full, a)], capture_output=True, text=True, encoding="utf-8", errors="replace")
def git(*a, ok=(0,)):
    r = run(*a)
    if r.returncode not in ok: raise CantCheck("git %s: %s" % (" ".join(a[:3]), r.stderr.strip()[:200]))
    return r.stdout
def show(ref, path):
    r = run("show", ref + ":" + path)
    return r.stdout.replace("\r\n", "\n") if r.returncode == 0 else None
def sha(ref):
    r = run("rev-parse", "--verify", "-q", ref + "^{commit}")
    return r.stdout.strip() if r.returncode == 0 else None
def inside(old, new): return run("merge-base", "--is-ancestor", old, new).returncode == 0
def fork(base, head): return git("merge-base", base, head).strip()
def changed(base, head):
    """{path: A, M or D} of what the branch itself changed. What it took from the base doesn't count."""
    out = {l.split("\t")[-1]: l[0] for l in git("diff", "--no-renames", "--name-status", base + "..." + head).split("\n") if l}
    odd = [p for p in out if p.startswith('"')]
    return cant("a file name Windows can't hold: " + odd[0]) if odd else out
TREES = {}
def tree(commit):
    """{path: mode and content} at a commit, read once."""
    if commit not in TREES: TREES[commit] = {l.split("\t", 1)[1]: l.split("\t", 1)[0] for l in git("ls-tree", "-r", commit).split("\n") if l}
    return TREES[commit]

def sort_of(path):
    p = path.lower()
    if path.startswith(RECORDS) or path == LOG: return "record"
    if p.startswith("process/test_"): return "tests"
    if p == "claude.md" or p.endswith("/claude.md") or p.startswith(("process/", ".claude/", ".github/")) or p == "docs/testing/test-design.md": return "process"
    if p.startswith(("docs/", "docs-site/src/content/", "docs-site/src/assets/", "docs-site/public/", "site/", "changes/")) or p in ("readme.md", "plan.md"): return "product" if p.endswith(CODE_FILE + BINARY + (".html", ".htm", ".xhtml", ".svg", ".astro", ".jsx", ".tsx", ".psd1", ".hta")) else "words"
    if p.startswith("tests/") and p.endswith("/readme.md"): return "words"
    if p.startswith(("tests/", "corpus/")) or "/test/" in p: return "tests"
    return "product"
CODE = ("product", "tests", "process")
def own_lines(base, commit, only=None):
    """{path: the lines the branch adds and removes}, for every file or for the one named."""
    out, path, body = collections.defaultdict(list), None, False
    for l in git("diff", "--no-renames", "--no-color", "--ignore-cr-at-eol", "--text", "-U0", base + "..." + commit, "--", *([only] if only else [".", *(":(exclude,icase)*" + e for e in PICTURES + BINARY)])).split("\n"):
        if l.startswith("diff --git "): path, body = None, False
        elif l.startswith("@@"): body = True
        elif not body and l.startswith(("--- ", "+++ ")):
            p = l[4:].rstrip("\t")
            if p != "/dev/null": path = p[2:]
        elif body and path and l[:1] in ("+", "-"): out[path].append(l)
    return out
def moved_since(base, then, now, paths):
    """Which of the branch's own files aren't what they were at an earlier commit, apart from what main brought in."""
    a, b, m1, m2 = tree(then), tree(now), tree(fork(base, then)), tree(fork(base, now)); late = []
    for p in sorted(paths):
        if b.get(p) == m2.get(p) or a.get(p) == b.get(p) and m1.get(p) == m2.get(p): continue
        if m1.get(p) != m2.get(p) and own_lines(base, then, p).get(p, []) == own_lines(base, now, p).get(p, []): continue     # only main changed it
        late.append(p)
    return late

# ---- the record -------------------------------------------------------------------------------------------------
def read_record(text):
    head, _, body = (text or "").lstrip("\ufeff").partition("\n\n")
    f, bad = collections.defaultdict(list), []
    for l in head.split("\n"):
        m = re.fullmatch(r"([A-Z][A-Za-z ]+?):\s*(.*)", l)
        if m and m.group(1) in FIELDS: f[m.group(1)].append(m.group(2).strip())
        elif l.strip(): bad.append(l)
    looks = []
    for i, v in enumerate(f["Look"], 1):
        m = re.fullmatch(r"(%s), serious (\d+), other (\d+)" % SHA, v)
        sec = re.search(r"^## Look %d\b[^\n]*\n(.*?)(?=^## |\Z)" % i, body, re.M | re.S)
        looks.append(dict(ok=bool(m), commit=m and m.group(1), serious=m and int(m.group(2)), other=m and int(m.group(3)), text=sec and sec.group(1) or "", raw=v))
    return f, looks, bad
def pieces(f): return [x.strip() for x in ", ".join(f["Piece"]).split(",") if x.strip()]
def faults(f):
    """Fault: <issue> | <cause> | <found by> | <should have been caught by> | <came in with> | <what changed>"""
    return [[c.strip() for c in x.split("|")] for x in f["Fault"]]
ADDED = {}
def landed(ref):
    """[(commit, path, fields, looks)] of every record merged into ref, oldest first. What was taken back stays in, so ask gone()."""
    at = sha(ref) or cant("no commit called " + ref)
    if at not in ADDED:
        out, c = [], None
        for l in git("log", "--first-parent", "-m", "--reverse", "--diff-filter=A", "--name-only", "--format=@%H", at, "--", RECORDS).split("\n"):
            if l[:1] == "@": c = l[1:]
            elif l.endswith(".md"): out.append((c, l, *read_record(show(c, l))[:2]))
        ADDED[at] = out
    return ADDED[at]
def standing_records(ref):
    """{piece: (commit, path, fields)} of what is merged and wasn't taken back since."""
    out = {}
    for c, p, f, _ in landed(ref):
        for i in pieces(f): out.pop(i, None) if f["Kind"][:1] == ["revert"] else out.__setitem__(i, (c, p, f))
    return out
def version(ref): return (re.search(r"^Version (\d+)", show(ref, BOOK) or "", re.M) or [None, None])[1]

def reverts(base, head, f):
    """Is the branch exactly one merge taken back, and nothing else?"""
    c = sha(f["Reverts"][0]) if f["Reverts"] else None
    if not c or not inside(c, base): return False
    def lines(d, flip): return {p: sorted({"+": "-", "-": "+"}[l[0]] * flip + l[0] * (not flip) + l[1:] for l in v) for p, v in d.items() if sort_of(p) != "record"}
    return lines(own_lines(c + "^1", c), True) == lines(own_lines(base, head), False)

def check(base, head, github=None, rows=None, passes=None, gone=()):
    """Every reason to refuse the change between base and head. Raises CantCheck when it can't tell."""
    base, h = sha(base) or cant("no commit called " + base), sha(head) or cant("no commit called " + head)
    files = changed(base, h); no = []; say = lambda rule, text: no.append(R(rule, text)); start = fork(base, h)
    if not files: return [R("form", "the branch changes nothing. Commit first")], None
    if {sort_of(p) for p in files} <= {"words"}: return [], None                  # documents and pictures need no record
    recs = [p for p in files if re.fullmatch(re.escape(RECORDS) + r"[^/]+\.md", p) and files[p] == "A"]
    if len(recs) != 1: return [R("form", "a change needs exactly one new record, process/records/<last part of the branch name>.md, and this has %d. The playbook shows the form" % len(recs))], None
    f, looks, bad = read_record(show(h, recs[0])); one = lambda k: f[k][0] if f[k] else ""
    for l in bad: say("form", "the record has a line nobody can read: " + l[:80])
    for k in NEEDED:
        if len(f[k]) != 1 or not one(k): say("form", "the record needs one line “%s:”" % k)
    kind = one("Kind"); mine = own_lines(base, h); product = [p for p in files if sort_of(p) == "product"]
    if kind not in KINDS: say("form", "Kind is one of: " + ", ".join(KINDS))
    if not re.fullmatch(r"\d\d", one("Plan")) and not (one("Plan") == "none, small fix" and kind != "feature"): say("form", "Plan is the plan file’s two digits, or “none, small fix” for anything but a feature")
    if kind in ("tests", "tooling") and product: say("form", "%s changes the product (%s), so it isn’t only %s" % (recs[0], product[0], kind))
    for p in files:
        if p.startswith(RECORDS) and p not in recs and kind != "revert": say("form", "%s belongs to another change" % p)
    for p in files:
        if p.lower().endswith(CODE_FILE) and any("\0" in l for l in mine.get(p, [])): say("form", "%s isn’t saved as UTF-8, so nobody can see what changed in it" % p)
    want = version(base) or version(h) or cant("no version line in " + BOOK)
    if version(h) != want and BOOK not in files: say("playbook", "main’s playbook is newer than the branch’s. Bring in main, then read what changed in process/log.md")
    if one("Playbook") != want: say("playbook", "written for playbook %s, and main has %s. Bring in main, read what changed in process/log.md, then change the line" % (one("Playbook") or "?", want))
    undo = kind == "revert" and reverts(base, h, f)
    if kind == "revert" and not undo: say("form", "Reverts names a merge on main, and the branch takes exactly that merge back and nothing else")

    # cases first, seen failing, and not bent to fit afterwards
    cases = one("Cases"); c = sha(cases) if re.fullmatch(SHA, cases) else None
    named_ok = {x.split(",")[0].strip() for x in f["Case changed"] if x.partition(",")[2].strip()}; excused = {p for p in {*files, *(changed(base, c) if c else ())} if p in named_ok or any(re.search(r"[.-]recordings?/$", x) and p.startswith(x) for x in named_ok)}
    log = "\n".join(mine.get(LOG, [])); says = lambda w: kind == "release" and re.search(r"^\+%s " % w, log, re.M); ice = frozen(base); reopen = says("Open again"); urgent = not reopen and (says("Frozen") or ice and kind == "release")
    if ice and says("Frozen"): say("form", "main is frozen already. Another urgent fix adds no Frozen line and goes back no further")
    goal, clash, sides = None, set(), []                                         # what the shipped folders have to be: the last release, or later the waiting work and the urgent fixes merged
    if urgent and not ice:
        goal = last_tag(start) or cant("no v* tag to go back to"); since = [p for p in changed(start, base) if SHIPPED.match(p)]
        if since: say("form", "main took in %s after this branch started. Bring in main, and go back again" % since[0])
    elif reopen:
        if not frozen(start): cant("main isn’t frozen, so there’s nothing to open again")
        goal, clash, *sides = opened(start)
    put_back = lambda commit, p: bool(goal) and p not in clash and SHIPPED.match(p) and tree(commit).get(p) == tree(goal).get(p)
    if goal:
        now, main = tree(h), tree(start); every = sorted(p for p in {*now, *main, *tree(goal)} if SHIPPED.match(p) and not (reopen and p in named_ok))
        wrong = [p for p in every if (not joined(goal, h, p) or now.get(p) in (main.get(p), *(tree(x).get(p) for x in sides)) if p in clash else now.get(p) != tree(goal).get(p) and (reopen or now.get(p) == main.get(p)))]
        if wrong: say("form", "%s: %d files, such as %s%s" % ("still holds work that no release has" if urgent else "isn’t the waiting work and the urgent fixes put together", len(wrong), wrong[0], "" if urgent else ". Say why in “Case changed: %s, …” if it has to differ" % wrong[0]))
    if undo: pass
    elif cases.startswith("none, "):
        if kind in ("feature", "fix") or urgent: say("cases", "a %s needs cases that failed first" % kind)
    elif not c or not inside(c, h) or inside(c, base): say("cases", "Cases isn’t a commit on this branch: " + (cases or "empty"))
    else:
        early, lines = [p for p in changed(base, c) if not put_back(c, p)], own_lines(base, c)
        if not any(sort_of(p) == "tests" for p in early): say("cases", "the cases commit holds no test")
        for p in early:
            if sort_of(p) == "product" and not re.search(r"^\+\s*(?!//).*throw new NotImplementedException", "\n".join(lines.get(p, [])), re.M): say("cases", "%s was changed before the cases were written. Only an empty stub may be there" % p)
            if sort_of(p) == "tests" and p not in excused and collections.Counter(l for l in lines.get(p, []) if l[0] == "+") - collections.Counter(mine.get(p, [])): say("cases", "%s: a case was changed or removed after it was written. Say why in “Case changed: %s, …”" % (p, p))
        if github is not None:
            jobs = r"(test \(|scripts$|feedback-worker$%s)" % ("|docs$" if any(p.startswith("docs-site/") for p in early) else ""); red = {r["name"] for r in github(start) if r["conclusion"] == "failure"}
            runs = [r for r in github(c) if re.match(jobs, r["name"]) and r["name"] not in red]; ends = [r["conclusion"] for r in runs]; shards = [r["conclusion"] for r in runs if r["name"].startswith("test (")]
            if not runs or any(e in (None, "cancelled") for e in ends): say("cases", "GitHub has no finished run for the cases commit %s. Push that commit by itself on another branch name and pull request, or push the cases again, and wait for the run to finish" % cases)
            elif "failure" not in ends: say("cases", "the cases passed before the change was made, so they prove nothing")
            elif len(shards) > 2 and set(shards) == {"failure"}: say("cases", "every group of tests failed on the cases commit, so it didn’t compile. Give new code a stub")
    if not undo:
        old = tree(start)
        for p in files:                                                          # tests that were there before
            if put_back(h, p): continue
            if sort_of(p) == "tests" and p in old and p not in excused and (not p.startswith("corpus/") or "label" in p or "judg" in p):
                if files[p] == "D" or any(l[0] == "-" and l[1:].strip() for l in mine.get(p, [])): say("cases", "%s: a test that was there before was changed or removed. Say why in “Case changed: %s, …”" % (p, p))
            if sort_of(p) == "tests" and p not in excused and WEAKER.search("\n".join(l for l in mine.get(p, []) if l[0] == "+")): say("cases", "%s: a test is skipped or always passes" % p)

    # someone else looked, and at the newest code
    code = {p for p in files if sort_of(p) in CODE}
    if not looks and not undo: say("look", "nobody has looked at it")
    for i, k in enumerate(looks, 1):
        if not k["ok"]: say("look", "Look %d isn’t “<commit>, serious N, other N”: %s" % (i, k["raw"])); continue
        for word in ("serious", "other"):
            got = re.findall(r"^\s*[-*]\s*%s\b.*" % word, k["text"], re.M | re.I)
            if len(got) != k[word]: say("look", "Look %d says %s %d, and %d lines start with “- %s:” under “## Look %d”" % (i, word, k[word], len(got), word, i))
            if any(not re.search(r"\bshown by: *\S", g) for g in got): say("look", "Look %d: each %s line ends with “shown by: …”. What nothing shows is left out" % (i, word))
        if not re.search(r"^By: a new agent\b", k["text"], re.M): say("look", "Look %d isn’t by someone else: “By: a new agent, <its model>”. Nobody looks at their own work" % i)
        for part in ("Tried:", "Broke on purpose:", "Not checked:"):
            if not re.search(r"^%s \S" % part, k["text"], re.M): say("look", "Look %d doesn’t fill in “%s”" % (i, part))
    good = [k for k in looks if k["ok"]]
    if good:
        if any(len([x for x in v.split(",", 2) if x.strip()]) < 3 for v in f["Replanned"]): say("look", "“Replanned: <commit>, <the belief that was wrong>, <what showed it>”")
        last = good[-1]; lc = sha(last["commit"]); again = sha(f["Replanned"][-1].split(",")[0]) if f["Replanned"] else None
        if last["serious"]: say("look", "the last look found something serious, so what was fixed needs another")
        if len([k for k in good if k["serious"] and not (again and sha(k["commit"]) and inside(sha(k["commit"]), again))]) >= 3: say("look", "three looks found something serious. The design goes back to its plan. After that, add “Replanned: <commit>, <the belief that was wrong>, <what showed it>”")
        if not lc or not inside(lc, h) or inside(lc, base): say("look", "the last look was at a commit that isn’t on this branch")
        else:
            late = moved_since(base, lc, h, code | {p for p in changed(base, lc) if sort_of(p) in CODE})
            if late: say("look", "changed since the last look: " + ", ".join(late[:5]))

    # what each kind of risk asks for
    risky = {p for p in files if not put_back(h, p) and (HIS_PC.search(p) or sort_of(p) in ("product", "process") and p not in ("process/hs.py", "process/measure.py") and (RISKY_PATH.search(p) or p.lower().endswith(CODE_FILE) and RISKY_CODE.search("\n".join(mine.get(p, []))) or p.lower().endswith(BINARY)))}
    sec = one("Security look"); m = re.fullmatch(r"(%s), clean" % SHA, sec); sc = m and sha(m.group(1))
    if m and (not sc or not inside(sc, h) or inside(sc, base)): say("security", "the security look was at a commit that isn’t on this branch")
    elif m:
        late = moved_since(base, sc, h, risky | {p for p in code if sort_of(p) == "product"})
        if late: say("security", "changed since the security look: " + ", ".join(late[:4]))
    elif sec and sec != "not needed": say("security", "Security look is “<commit>, clean” or “not needed”. What it found never goes here")
    elif risky and not undo: say("security", "needs a security look, because of " + ", ".join(sorted(risky)[:4]))
    his = sorted(p for p in files if ARTHURS.search(p))
    if (his or kind == "release") and not re.fullmatch(r"\d{4}-\d\d-\d\d, [“\"].+[”\"]", one("Arthur")): say("arthur", "updates, the installer, signing and release steps wait for his own yes: “Arthur: <date>, “his words””. " + ", ".join(his[:3]))
    if not undo and any(SHARED_READING.search(p) and not put_back(h, p) for p in files) and not re.match(r"\d+ changed\b", one("Compared")): say("compared", "changes how text is read, so compare the test topics before and after: “Compared: N changed”")
    if not paid(base) and not undo:
        for p in files:
            hit = next((l for l in mine.get(p, []) if l[0] == "+" and PAID_CALL.search(l) and not NO_KEY.search(l)), None) if p.startswith((".github/", "scripts/")) or p.startswith("process/") and p.endswith(CODE_FILE) and not re.fullmatch(r"process/(test_)?hs\.py", p) else None
            if hit: say("paid", "%s would let something ask a paid AI by itself, and Arthur hasn’t allowed that: “%s”" % (p, hit[1:].strip()[:70]))
            if p.startswith(PROMPTS) and files[p] != "A" and not put_back(h, p): say("prompt", "%s is a prompt that writers use today, and nobody can try new words on a real AI yet. Put them in a new file that stays switched off" % p)
    if paid(h) and not paid(base) and not re.fullmatch(r"\d{4}-\d\d-\d\d, [“\"].+[”\"]", one("Arthur")): say("arthur", "paid AI is Arthur’s to allow: “Arthur: <date>, “his words””")
    fl = one("Flare")
    if fl and not re.match(r"none, \S", fl):
        for t in re.split(r",\s*", fl):
            if "tests/e2e/tests/%s.ps1" % t not in tree(h): say("flare", "there is no live test called " + t)
    if "process/hs.py" in files and "process/test_hs.py" not in files: say("tool", "the tool changed and its own good and bad cases didn’t")
    if kind not in ("release", "revert"): no += new_waits(mine)
    no += sizes(h)

    # every fault teaches something
    if (kind == "fix" or urgent) and not f["Fault"]: say("fault", "a fix says what it teaches: “Fault: <issue> | <cause> | <found by> | <should have been caught by> | <came in with> | <what changed in that check>”")
    before = [x[1] for _, _, g, _ in landed(base) for x in faults(g) if len(x) == 6]
    for r in faults(f):
        if len(r) != 6 or not all(r): say("fault", "a Fault line has six filled parts: " + " | ".join(r)[:80]); continue
        for v, names, what in ((r[1], CAUSES, "causes"), (r[2], FOUND_BY, "finders"), (r[3], CATCHERS, "checks")):
            if v not in names: say("fault", "“%s” isn’t one of the %s: %s" % (v, what, ", ".join(names)))
        if not re.fullmatch(r"before|not known|private|#\d+|" + SHA, r[4]): say("fault", "“Came in with” is a commit, a pull request, “before” or “not known”: " + r[4])
        level, _, what = r[5].partition(":")
        if level.strip() not in LEVELS or not what.strip(): say("fault", "what changed starts with the strongest of these that works, then a colon and what it is: " + ", ".join(LEVELS))
        elif r[1] in before and level.strip() in ("words", "nothing") and (level.strip() == "nothing" or "because" not in what): say("fault", "“%s” has happened before, so this time a design, type, build check or test has to change. Words count only with “because” and why nothing stronger works" % r[1])

    if rows is not None: no += against_list(f, kind, m, fl, rows, base, passes, h, gone)
    skipped = {}
    for s in f["Skipped"]:
        rule, _, why = s.partition(", ")
        if rule not in CAN_SKIP or not why: say("form", "“%s” can’t be skipped. These can, with a reason: %s" % (rule, ", ".join(sorted(CAN_SKIP))))
        else: skipped[rule] = why
    for r in no:
        if r.rule in skipped: print("SKIPPED %s (%s): %s" % (r.rule, skipped[r.rule], r.text))
    return [r for r in no if r.rule not in skipped], dict(fields=f, looks=looks, skipped=skipped, path=recs[0])

def kind_for(rows):
    """What a branch's record calls itself, from the kinds of its pieces."""
    k = {r["Kind"].strip() for r in rows}; return "feature" if "feature" in k else "fix" if "fix" in k else None
def last_tag(ref): return sha(run("describe", "--tags", "--abbrev=0", "--match", "v[0-9]*", ref).stdout.strip() or "no-tag")
def joined(made, commit, path):
    """Whether a file both sides changed is what git merged, with only the lines they both changed written by hand, and no marker left."""
    text, whole = ((show(c, path) or "").rstrip("\n") + "\n" for c in (commit, made)); parts = re.split(r"(?ms)^<{7} .*?^>{7} [^\n]*\n", whole)
    marks = lambda t: len(re.findall(r"(?m)^(?:<{7} |>{7} |\|{7}|={7}$)", t))
    return marks(text) <= sum(map(marks, parts)) and in_order(text, parts)
def in_order(text, parts):
    """The parts follow each other, each from the start of a line, the first at the top and the last at the end."""
    if len(parts) == 1: return text == parts[0]
    t = "\n" + text; at = len(parts[0]) + 1                                       # plain searches, because a regular expression can take forever on lines that repeat
    if not t.startswith("\n" + parts[0]): return False
    for p in parts[1:-1]:
        i = t.find("\n" + p, at - 1)
        if i < 0: return False
        at = i + 1 + len(p)
    return t.endswith("\n" + parts[-1]) and len(t) - len(parts[-1]) >= at
def opened(ref):
    """Main before the freeze and main now, merged from the last release on: the tree, and the files where both changed the same lines."""
    before = sha(git("log", "--first-parent", "-m", "-G^Frozen ", "-n1", "--format=%H", ref, "--", LOG).strip() + "^1") or cant("can’t find the commit that froze main"); was = last_tag(before) or cant("no v* tag to go back to")
    out = git("merge-tree", "--write-tree", "--name-only", "--no-messages", "--merge-base=" + was, before, sha(ref), ok=(0, 1)).split("\n"); return out[0], {p for p in out[1:] if p}, before, was
SHIPPED = re.compile(r"^(src|styleguide|tools|tests|corpus|ref|installer|changes)/|^Directory\.Build\.props$")      # what release-house-style puts back
def frozen(ref): return (re.findall(r"^(Frozen|Open again) \d{4}-\d\d-\d\d", show(ref, LOG) or "", re.M) or [""])[-1] == "Frozen"
def paid(ref):
    """Whether Arthur has allowed paid AI. Main's log says so, and without a line the answer is no."""
    return bool(ref) and (re.findall(r"^(Paid AI allowed|No paid AI) \d{4}-\d\d-\d\d", show(ref, LOG) or "", re.M) or [""])[-1] == PAID
def against_list(f, kind, security, fl, rows, base, passes, at=None, gone=()):
    """What only the coordinator can see: the pieces on this branch, their approval, and what they wait for."""
    no = []; say = lambda t: no.append(R("list", t)); names = {r["Item"] for r in rows}; have = standing_records(base); want = kind_for(rows)
    if kind == "revert": return no
    if set(pieces(f)) != names: say("the record says %s, and on the list this branch is %s" % (", ".join(pieces(f)) or "nothing", ", ".join(sorted(names))))
    if frozen(base) and kind != "release": say("main is frozen for an urgent release, so nothing else merges")
    if bad_nights(passes) >= 2 and kind != "fix": say("two nights in a row failed in Flare, so only fixes merge")
    if want and kind not in (want, "release") or not want and kind == "fix": say("from the list this branch is a %s, and the record says %s" % (want or "shared part, so rework, tests, tooling or feature", kind))
    if any(r["Kind"].strip() == "fix" for r in rows) and not f["Fault"]: say("one of its pieces is a fix, so the record needs its Fault line")
    if at and f["Fault"] and kind == "release" and fl and not fl.startswith("none") and any(result(passes, t, None, at) != "pass" for t in re.split(r",\s*", fl)): say("an urgent fix passes its live tests before it merges, at this commit")
    for r in rows:
        ok = r["Approved by (his message)"].strip()
        if not ok: say("nobody approved %s. A feature needs Arthur’s message, and anything else at least “coordinator”" % r["Item"])
        elif r["Kind"].strip() == "feature" and ok == "coordinator": say("%s is a feature, so it needs Arthur’s own message" % r["Item"])
        if r["Security"].startswith("design") and not security: say("the list asks for a security look at " + r["Item"])
        if r["Needs a live run"].strip() == "yes" and fl.startswith("none"): say("the list asks for a live test of " + r["Item"])
        if PAID in r["Waits for"] and not paid(base): say("%s waits until Arthur allows paid AI" % r["Item"])
        if unanswered(r, base): say("%s waits for Flare’s answer to %s" % (r["Item"], ", ".join(unanswered(r, base))))
        for w in waits_on(r):
            if w in names or w in gone: continue
            if w not in have: say("%s waits for %s, which isn’t merged" % (r["Item"], w))
            elif not tried(have[w], passes, base): say("%s waits for %s, which hasn’t passed in Flare" % (r["Item"], w))
    return no

def is_wait(path, line):
    return path.startswith(SLEEP_WHERE) and not path.startswith(("process/hs.py", "process/test_")) and not path.endswith((".md", ".csv", ".recording", ".json")) and SLEEP.search(line) and not SLEEP_OK.search(line) and not line.lstrip().startswith(("#", "//"))
def new_waits(mine):
    """No new fixed wait. A line that only moved isn't new. A pause that is the point says so on its line."""
    gone = collections.Counter(l[1:].strip() for v in mine.values() for l in v if l[0] == "-"); out = []
    for p, v in sorted(mine.items()):
        for l in (x[1:].strip() for x in v if x[0] == "+" and is_wait(p, x[1:])):
            if gone[l]: gone[l] -= 1
            else: out.append(R("waits", "%s: a new fixed wait, “%s”. Wait for the thing itself, or say on the line why the pause is the point (# pacing: …)" % (p, l[:60])))
    return out
def all_waits(ref):
    seen = collections.Counter()
    for l in git("grep", "-nIiE", r"sleep|Task\.Delay|waitForTimeout|Pump\(null|ping +-n|\.WaitOne\(|Wait-Event|setTimeout|timeout +/t", ref, ok=(0, 1)).split("\n"):
        if l:
            path, _, line = l[len(ref) + 1:].split(":", 2)
            if is_wait(path, line): seen[path] += 1
    return seen
def sizes(ref):
    out = []; n = len((show(ref, BOOK) or "").split("\n")) - 1
    words = len((show(ref, "CLAUDE.md") or "").split())
    if words > GUIDE_WORDS: out.append(R("size", "CLAUDE.md has %d words, and %d is the most. What a check or the code already says can go" % (words, GUIDE_WORDS)))
    if n > BOOK_LINES: out.append(R("size", "the playbook has %d lines, and %d is the most" % (n, BOOK_LINES)))
    for p in tree(ref):
        if p.startswith(".claude/skills/") and p.endswith("/SKILL.md"):
            t = show(ref, p); n = len(t.split("\n")) - 1
            if "process/playbook.md" in t and n > SKILL_LINES: out.append(R("size", "%s has %d lines, and %d is the most" % (p, n, SKILL_LINES)))
    return out

def github_api(repo):
    def get(path):
        r = subprocess.run(["gh", "api", "repos/%s/%s" % (repo, path)], capture_output=True, text=True, encoding="utf-8")
        if r.returncode: raise CantCheck("GitHub: " + (r.stderr or r.stdout).strip()[:160])
        return json.loads(r.stdout)
    return get
def runs_from(where, repo):
    if where is None: return None
    if where == "api": g = github_api(repo); return lambda c: g("commits/%s/check-runs?per_page=100" % c)["check_runs"]
    with open(where, encoding="utf-8") as fh: d = json.load(fh)
    return lambda c: d.get(c) or d.get(c[:7]) or d.get(c[:8]) or []

# ---- the list ---------------------------------------------------------------------------------------------------
ITEM = re.compile(r"\b(?:[A-Z]{1,2})?\d+\.\d+\b|\bRS\.\d\b")
def read_list(path):
    with open(path, encoding="utf-8-sig", newline="") as fh: rows = list(csv.DictReader(fh))
    need = {"Item", "Title", "Branch", "Waits for", "Who has it", "Files it will likely change", "New files", "Approved by (his message)", "Security", "Needs a live run", "Risk", "Kind", "Step", "Flare answers it needs"}
    if not rows or need - set(rows[0]): raise CantCheck("the list has no column " + ", ".join(sorted(need - set(rows[0] if rows else []))))
    if len({r["Item"] for r in rows}) != len(rows): raise CantCheck("a piece is on the list twice")
    return {r["Item"]: r for r in rows if r["Step"][:1].isdigit()}        # a piece that isn't in 1.0.0 says so in place of a step
def unanswered(r, ref):
    """The questions for Flare that must be answered before this piece is built, and aren't."""
    ask = r.get("Flare answers it needs", "").replace(",", " ").split(); t = show(ref, ANSWERS) if ask and ref else None
    try: said = {k for k, v in json.loads(t or "{}").items() if v["answer"] in ("yes", "no", "couldnt-tell")}
    except (ValueError, AttributeError, KeyError, TypeError): cant(ANSWERS + " can’t be read")
    return [q for q in ask if q not in said]
def shipped(rows): return {i for i, r in rows.items() if r.get("Done (only what GitHub can’t show)", "").strip()}
def waits_on(r): return [i for i in ITEM.findall(r["Waits for"]) if i != r["Item"]]
def files_of(r): return {x.strip() for k in ("Files it will likely change", "New files") for x in r[k].split(";") if x.strip() and not x.strip().startswith("docs-site/src/content/")} - NO_CLASH
def problems(rows):
    out = [R("list", "%s waits for %s, which isn’t on the list" % (i, w)) for i, r in rows.items() for w in waits_on(r) if w not in rows]; state = {}
    def go(i, path):
        if state.get(i) == 1: out.append(R("list", "goes round in a circle: " + " > ".join(path[path.index(i):] + [i]))); return
        if state.get(i) == 2: return
        state[i] = 1
        for w in waits_on(rows[i]):
            if w in rows: go(w, path + [i])
        state[i] = 2
    for i in rows: go(i, [])
    return out

# Flare results: one line for each run, {"commit": …, "kind": "merge" | "night" | "again", "results": {"lint-menu": "pass" | "fail"}}.
# "again" is a second try. It's kept, and it never turns a failure into a pass.
def flare_passes(path):
    if not path: return None
    with open(path, encoding="utf-8-sig") as fh: out = [json.loads(l) for l in fh if l.strip()]
    for x in out:
        if x.get("kind") not in ("merge", "night", "again") or not isinstance(x.get("results"), dict) or not sha(str(x.get("commit"))): raise CantCheck("a Flare result needs commit, kind and results: " + json.dumps(x)[:120])
        if any(v not in ("pass", "fail", NO_AI) or v == NO_AI and not t.startswith("ai-") for t, v in x["results"].items()): raise CantCheck("a live test says pass or fail, and only an ai- test may say “%s”: %s" % (NO_AI, json.dumps(x)[:120]))
        x["commit"] = sha(x["commit"])
    return out
def bad_nights(passes):
    n = 0
    for x in reversed([x for x in passes or [] if x["kind"] == "night"]):
        if {v for v in x["results"].values() if v != NO_AI} == {"pass"}: break
        n += 1
    return n
def result(passes, test, since=None, at=None):
    """What a live test last said on a build that has the change: pass, fail or None. A fail stands until a newer commit passes."""
    said = {}
    for x in passes or []:
        if x["kind"] != "again" and x["results"].get(test, NO_AI) != NO_AI and (at and x["commit"] == at or since and inside(since, x["commit"])):
            if said.get(x["commit"]) != "fail": said.pop(x["commit"], None); said[x["commit"]] = x["results"][test]
    return list(said.values())[-1] if said else None
def live(f): return [] if not f["Flare"] or f["Flare"][0].startswith("none") else re.split(r",\s*", f["Flare"][0])
def tried(landing, passes, ref): return all(result(passes, t, landing[0]) == "pass" for t in live(landing[2]))

FORM = ("Ready", "Writes", "Unproven", "Hostile reader", "Cases", "Most likely fault")
JOIN = r"(?:(?:%s)(?:,? and |, | to |: ?))*" % ITEM.pattern.replace(r"\b", "")
def heading(t, item): return re.search(r"^(#+) %s%s(?![\w.]*\d).*$" % (JOIN, re.escape(item)), t, re.M) or re.search(r"^(#+) [^(\n]*\((?:%s)?%s(?![\w.]*\d).*$" % (JOIN, re.escape(item)), t, re.M)
def plan_for(plans, item, first=""):
    for n in sorted(os.listdir(plans), key=lambda n: (not n.startswith(first.strip() or " "), n)):      # the plan the list names, then any other
        if re.match(r"\d\d-.*\.md$", n):
            with open(os.path.join(plans, n), encoding="utf-8-sig") as fh: t = fh.read()
            if section(t, item): return n, t
    return None, None
def named(t, item):
    """The pieces the plan puts under one heading."""
    m = heading(t, item); return set(ITEM.findall(re.match(r"#+ " + JOIN + "(?:%s)?" % ITEM.pattern, m.group(0)).group(0))) if m else set()
def section(t, item):
    m = heading(t, item)
    if not m: return None
    e = re.search(r"^#{1,%d} " % len(m.group(1)), t[m.end():], re.M)
    return t[m.start(): m.end() + e.start() if e else len(t)]
def own(t, item):
    """The piece's own words: its section up to the first heading below it that names another piece."""
    s = section(t, item) or ""; cut = [m.start() for m in re.finditer(r"^#+ (.*)$", s, re.M) if m.start() and set(ITEM.findall(m.group(1))) - named(t, item) and heading(s[m.start():], ITEM.findall(m.group(1))[0])]
    return s[:cut[0]] if cut else s
def form(t, item): s = own(t, item); return {k: (re.search(r"^%s: *(.+)$" % k, s, re.M) or [None, ""])[1].strip() for k in FORM + ("Guard",)}
def unproven(t, item):
    u = form(t, item)["Unproven"]; return [R("plan", "%s: Flare hasn’t been asked yet: %s" % (item, u))] if u not in ("", "nothing") else []
def plan_ready(t, item, shared=False):
    if section(t, item) is None: return [R("plan", "%s has no heading in the plan" % item)]
    f = form(t, item); empty = [k for k in FORM if not f[k]]; no = unproven(t, item)
    if empty: no.append(R("plan", "%s: the form isn’t filled in: %s" % (item, ", ".join(empty))))
    if f["Ready"] and f["Ready"] != "yes": no.append(R("plan", "%s isn’t ready: %s" % (item, f["Ready"])))
    if re.search("closed|outside|shared", f["Writes"]) and not re.match(r"found ([1-9]\d*, 0 left$|0, 0 left, tried \S.*)", f["Hostile reader"]): no.append(R("plan", "%s changes files, so a hostile reader has to try it until nothing is left: “found 4, 0 left”, or “found 0, 0 left, tried …”" % item))
    if shared and not f["Guard"]: no.append(R("plan", "%s is a shared part: “Guard: <what a later change can no longer do, and what the message says to use>”, or “none, <why>”" % item))
    return no
def small(r): return r["Kind"].strip() == "fix" and r["Risk"].strip() == "low"
def ready_in(plans, rows, ref=None):
    def ready(i):
        n, t = plan_for(plans, i, rows[i].get("Plan") or ""); ask = unanswered(rows[i], ref)
        if PAID in rows[i]["Waits for"] and not paid(ref): return [R("paid", "%s waits until Arthur allows paid AI" % i)]
        if ask: return [R("plan", "%s waits for Flare’s answer to %s" % (i, ", ".join(ask)))]
        if small(rows[i]):
            if not t and rows[i].get("Plan", "").strip().isdigit(): return [R("plan", "%s: the list names plan %s, and no heading there is about it. Start a planner with plan-a-piece" % (i, rows[i]["Plan"].strip()))]
            return unproven(t, i) if t else []
        if not t: return [R("plan", "no plan covers it. Start a planner with plan-a-piece")]
        extra = {x for x in named(t, i) if x in rows and rows[x]["Branch"].strip() != rows[i]["Branch"].strip()}
        return plan_ready(t, i, rows[i]["Kind"].strip() == "shared") + ([R("plan", "the plan builds %s together with %s, and the list has them on different branches" % (i, ", ".join(sorted(extra))))] if extra else [])
    return ready

def standing(rows, ref, passes, remote="origin"):
    """What is merged, tried and under way, from the repository and the list."""
    done = {i: x for i, x in standing_records(ref).items()}; ok = {i for i, x in done.items() if tried(x, passes, ref)}
    for i in shipped(rows) - set(done): done[i] = None; ok.add(i)
    heads = {l.split("/", 3)[3] for l in git("for-each-ref", "--format=%(refname)", "refs/remotes/" + remote).split("\n") if l}
    return done, ok, {i: r["Branch"].strip() for i, r in rows.items() if i not in done and (r["Branch"].strip() in heads or r["Who has it"].strip())}, heads
def clash(a, b): return sorted(x for x in a for y in b if x == y or x.endswith("/") and y.startswith(x) or y.endswith("/") and x.startswith(y))
def choose(rows, done, ok, busy, taken, ready, n, fixes_only=False):
    """The next pieces, in the list's order with new fixes first, and why each other one waits. Pieces on one branch go out together. Same input, same answer."""
    pick, why, place = [], {}, {i: k for k, i in enumerate(rows)}; taken = set(taken); sets = collections.OrderedDict()
    first = lambda i: float(rows[i]["Order"] or (0 if rows[i]["Kind"].strip() == "fix" else 1e9))
    for i in sorted((i for i in rows if i not in done and i not in busy), key=lambda i: (first(i), place[i])): sets.setdefault(rows[i]["Branch"].strip() or i, []).append(i)
    for branch, group in sets.items():
        files = set().union(*(files_of(rows[i]) for i in group)); need = sorted({w for i in group for w in waits_on(rows[i]) if w not in ok and w not in group}); hit = clash(files, taken); open_ = [x.text for i in group for x in ready(i)]
        if need: w = "waits for " + ", ".join(x + (" to pass in Flare" if x in done else "") for x in need)
        elif fixes_only and any(rows[i]["Kind"].strip() != "fix" for i in group): w = "only fixes start until a night passes in Flare"
        elif any(not rows[i]["Approved by (his message)"].strip() for i in group): w = "not approved"
        elif not rows[group[0]]["Branch"].strip(): w = "no branch name on the list"
        elif open_: w = open_[0]
        elif hit: w = "same file as open work: " + hit[0]
        elif len(pick) >= n: w = "ready, next in line"
        else: pick.append(group); taken |= files; continue
        for i in group: why[i] = w
    return pick, why

def order(rows):
    """How far the work can run side by side, from the real dependencies. Counts merges, never time. Pieces on one branch are one merge."""
    unit = {i: r["Branch"].strip() or i for i, r in rows.items()}; name = collections.OrderedDict()
    for i, u in unit.items(): name.setdefault(u, []).append(i)
    before = {u: sorted({unit[w] for i in g for w in waits_on(rows[i]) if w in rows} - {u}) for u, g in name.items()}; files = {u: set().union(*(files_of(rows[i]) for i in g)) for u, g in name.items()}
    after = {u: [] for u in name}; place = {u: k for k, u in enumerate(name)}; busy_ = set()
    for u, ws in before.items():
        for w in ws: after[w].append(u)
    depth, height, chain = {}, {}, {}
    def down(i):
        if i not in depth: best = max(before[i], key=lambda w: (down(w), -place[w]), default=None); depth[i] = 1 + (depth[best] if best else 0); chain[i] = (chain[best] if best else []) + [i]
        return depth[i]
    def up(i):
        if i not in height: height[i] = 1 + max((up(j) for j in after[i]), default=0)
        return height[i]
    def circle(u, path):
        if u in path: cant("branches wait for each other in a circle: " + " > ".join(path[path.index(u):] + [u]))
        if u not in busy_: [circle(w, path + [u]) for w in before[u]]; busy_.add(u)
    for u in name: circle(u, [])
    for i in name: down(i); up(i)
    def rounds(n, share=True):
        left, done, k = set(name), set(), 0
        while left:
            k += 1; go, taken = [], set()
            for i in sorted((i for i in left if all(w in done for w in before[i])), key=lambda i: (-height[i], place[i])):
                if len(go) < n and not (share and files[i] & taken): go.append(i); taken |= files[i]
            left -= set(go); done |= set(go)
        return k
    hot = collections.Counter(p for f in files.values() for p in f); top = lambda c: sorted(c.items(), key=lambda x: (-x[1], x[0]))[:8]; N = (3, 5, 8, 12, 16, 20)
    label = lambda u: "+".join(name[u]); return dict(pieces=len(rows), merges=len(name), chain=[label(u) for u in max(chain.values(), key=len)], hot=top(hot), after=top({label(i): len(v) for i, v in after.items()}), rounds={n: rounds(n) for n in N}, alone={n: rounds(n, False) for n in N}, blank=sum(not f for f in files.values()))

def brief(item, rows, plans, ref=None):
    r = rows.get(item) or cant("%s isn’t on the list" % item); group = [x for x in rows.values() if x["Branch"].strip() and x["Branch"] == r["Branch"]] or [r]; no, texts = [], []
    for x in group:
        n, t = plan_for(plans, x["Item"], x.get("Plan") or ""); no += ready_in(plans, rows, ref)(x["Item"])
        if not x["Approved by (his message)"].strip(): no.append(R("list", "nobody approved " + x["Item"]))
        s = section(t, x["Item"]) if t else None
        if s and s not in [y for _, y in texts]: texts.append((n, s))
        whole = x.get("Part of", "").strip(); n, t = plan_for(plans, whole, x.get("Plan") or "") if whole else (None, None)
        if t and section(t, whole) not in [y for _, y in texts]: texts.append((n + ", the whole piece " + whole + ". Build only the part above", section(t, whole)))
    if not r["Branch"].strip(): no.append(R("list", item + " has no branch name"))
    if no: return no, None
    keys = ("Title", "What the plan changed", "What it gives", "Kind", "Risk", "Security", "Needs a live run", "Files it will likely change", "New files", "Tests")
    out = ["Build %s of House Style, from first case to finished pull request." % ", ".join(x["Item"] for x in group), "",
        "Read first, in the house-style checkout: CLAUDE.md, process/playbook.md, .claude/skills/build-a-piece/SKILL.md%s." % (", .claude/skills/fix-a-fault/SKILL.md" if kind_for(group) == "fix" else ""),
        "The plan wins over the list where they differ, except where the list says “Settled:”. Say so in your report.", "Approved: %s." % "; ".join(sorted({x["Approved by (his message)"] for x in group})), "",
        "Branch: %s. If GitHub has it already, go on from there, and otherwise start from the newest main. Record: %s%s.md. Plan: %s." % (r["Branch"].strip(), RECORDS, r["Branch"].strip().split("/")[-1], ", ".join(sorted({n[:2] for n, _ in texts})) or "none, small fix"),
        "The record says “Piece: %s” and “Kind: %s”." % (", ".join(x["Item"] for x in group), kind_for(group) or "rework, tests, tooling or feature, whichever it is")]
    if any(x["Needs a live run"].strip() == "yes" for x in group): out.append("It names at least one live test, new or old.")
    if any(x["Security"].startswith("design") for x in group): out.append("It needs a security look, whatever the tool says.")
    out += ["If your session may push only to a branch of its own, use that one, name the record after it, and say its name in your first report.", "The files below are at least these. Don’t merge, release, or start another piece. A question for Arthur goes in your report."]
    for x in group: out += ["", "## Piece " + x["Item"]] + ["%s: %s" % (k, x[k]) for k in keys if x.get(k, "").strip()]
    for n, s in texts: out += ["", "## Plan, from " + n, "", re.sub(r"^#", "###", s.strip(), count=1)]
    return [], "\n".join(out)

# ---- watching ---------------------------------------------------------------------------------------------------
def last_look(ref):
    m = re.findall(r"^- Looked back \d{4}-\d\d-\d\d at (%s)" % SHA, show(ref, LOG) or "", re.M)
    return sha(m[-1]) or cant("the log’s last look back names no commit") if m else git("log", "--first-parent", "-m", "--diff-filter=A", "--format=%H", ref, "--", BOOK).split("\n")[-2:][0] or cant("main has no playbook yet")
def let_in(list_path):
    """The commits hs.py merge said yes to. Each was judged by the rules of its day, so nobody judges it again."""
    p = os.path.join(os.path.dirname(os.path.abspath(list_path)), "events.jsonl")
    if not os.path.exists(p): return set()
    with open(p, encoding="utf-8") as fh: return {e["text"] for e in map(json.loads, filter(str.strip, fh)) if e["what"] == "merge passed"}
def watch(ref, since=None, github=None, passes=None, now=None, remote="origin", rows=None, judged=()):
    now = now or dt.datetime.now(dt.timezone.utc); act, unread, merges = [], [], 0; since = sha(since or last_look(ref)) or cant("no such commit to look since")
    for l in git("log", "--first-parent", "--reverse", "--format=%H %P", since + ".." + ref).split("\n"):
        if not l: continue
        c, *parents = l.split(); name = git("log", "-1", "--format=%s", c).strip()[:70]
        if len(parents) < 2:
            if {sort_of(p) for p in git("diff", "--name-only", parents[0], c).split("\n") if p} - {"words"}: act.append(("skipped", "pushed straight to main: " + name))
            continue
        merges += 1; clean = run("merge-tree", "--write-tree", *parents)
        if clean.returncode or clean.stdout.split()[0] != git("rev-parse", c + "^{tree}").strip(): act.append(("skipped", "%s: something was changed inside the merge itself" % name))
        no, rec = ([], None) if parents[1] in judged else check(parents[0], parents[1])
        for r in no: act.append(("skipped", "%s: %s" % (name, r.text)))
        own = [f for c2, _, f, _ in landed(ref) if c2 == c]
        for k, _, why in (x.partition(", ") for f in own for x in f["Skipped"]): act.append(("overridden", "%s: %s, %s" % (name, k, why)))
    if passes is None: unread.append("Flare results")
    else:
        for i, x in sorted(standing_records(ref).items()):
            said = {t: result(passes, t, x[0]) for t in live(x[2])}; bad = [t for t, v in said.items() if v == "fail"]; none = [t for t, v in said.items() if v is None]
            if bad: act.append(("flare", "%s failed for %s" % (", ".join(bad), i)))
            if none: act.append(("untried", "%s is merged, and nobody has run %s on it" % (i, ", ".join(none))))
        n = bad_nights(passes); newest = [x for x in passes if x["kind"] != "again"][-1:]
        if n: act.append(("flare", "%d failed night%s in a row" % (n, "s" * (n > 1))))
        for x in newest:
            fails = sorted(t for t in x["results"] if result(passes, t, None, x["commit"]) == "fail")
            if fails: act.append(("flare", "failed in the newest run: " + ", ".join(fails)))
            missed = {p[len("tests/e2e/tests/"):-4] for p in tree(x["commit"]) if re.fullmatch(r"tests/e2e/tests/[^/]+\.ps1", p)} - {t for t, v in x["results"].items() if v != NO_AI or not paid(ref)}
            if x["kind"] == "night" and missed: act.append(("untried", "last night left out %d live tests, such as %s" % (len(missed), sorted(missed)[0])))
        for x in passes:
            if x["kind"] == "again" and "pass" in x["results"].values() and inside(since, x["commit"]): act.append(("rerun", "passed only the second time: " + ", ".join(t for t, v in x["results"].items() if v == "pass")))
    book = version(ref) or cant("no version in the playbook"); ours = {r["Branch"].strip() for r in (rows or {}).values()} - {""}; done = standing_records(ref); heads = set()
    if frozen(ref): act.append(("frozen", "main is frozen for an urgent release. Nothing starts or merges until it’s open again"))
    for l in git("for-each-ref", "--format=%(refname) %(committerdate:unix)", "refs/remotes/" + remote).split("\n"):
        if not l: continue
        b, at = l.split(); short = b.split("/", 3)[3]
        heads.add(short)
        if short in ("HEAD", "main") or run("merge-base", ref, b).returncode or inside(b, ref): continue
        new = [p for p, s in changed(ref, b).items() if p.startswith(RECORDS) and s == "A"]
        if not new and short not in ours: continue
        hours = (now.timestamp() - int(at)) / 3600
        if version(b) != book: act.append(("old copy", "%s follows playbook %s, and main has %s" % (short, version(b), book)))
        if hours > QUIET_HOURS: act.append(("stuck", "%s has been quiet for %d hours" % (short, hours)))
    for i, r in (rows or {}).items():
        if r["Who has it"].strip() and i not in done and r["Branch"].strip() not in heads: act.append(("stuck", "%s was handed out, and GitHub has no branch for it yet" % i))
    if merges and any(inside(since, t) and sha(t) != since for t in git("tag", "--merged", ref, "--list", "v*").split()): act.append(("look back", "there was a release since the last look back"))
    if merges >= LOOK_BACK: act.append(("look back", "%d merges since the last look back" % merges))
    if github:
        try:
            for r in github("actions/runs?per_page=100&created=%3E%3D" + (now - dt.timedelta(days=1)).strftime("%Y-%m-%d"))["workflow_runs"]:
                if r["name"] in ("build", "security") and r["conclusion"] == "failure" and r["head_branch"] == "main": act.append(("main", "%s failed on main" % r["name"]))
                elif r["name"] == "build" and r.get("run_attempt", 1) > 1: act.append(("rerun", "build was run again on " + r["head_branch"]))
        except CantCheck: unread.append("GitHub’s runs")
    else: unread.append("GitHub’s runs")
    rank = ["main", "frozen", "flare", "skipped", "untried", "rerun", "stuck", "old copy", "overridden", "look back"]; act = sorted(dict.fromkeys(act), key=lambda x: rank.index(x[0])); bad = len({t.split(": ")[0] for k, t in act if k == "skipped"})
    words = "%d of %d merges skipped a step" % (bad, merges) if bad else ("%d to look at" % len(act) if act else "All %d merges followed the steps" % merges if merges else "Nothing merged yet")
    return dict(checked_at=now.strftime("%Y-%m-%dT%H:%M:%SZ"), since=since, merges=merges, words=words, act=act, unread=unread)

def numbers(ref, since=None):
    since = sha(since or last_look(ref)) or cant("no such commit"); recs = [(f, looks) for c, _, f, looks in landed(ref) if not inside(c, since)]; serious, skips = collections.Counter(), collections.Counter()
    fs = [x for f, _ in recs for x in faults(f) if len(x) == 6]
    for f, looks in recs:
        for n, k in enumerate(looks, 1): serious["look %d" % n] += k["serious"] or 0
        for x in f["Skipped"]: skips[x.split(",")[0]] += 1
    count = lambda i: dict(sorted(collections.Counter(x[i] for x in fs).items(), key=lambda x: (-x[1], x[0])))
    return {"since": since, "changes with a record": len(recs), "faults fixed": len(fs), "which check should have caught them": count(3), "causes": count(1), "found by": count(2), "what they changed": dict(sorted(collections.Counter(x[5].split(":")[0] for x in fs).items(), key=lambda x: (-x[1], x[0]))), "serious findings": dict(serious), "steps skipped with a reason": dict(skips)}

# ---- command line -----------------------------------------------------------------------------------------------
def refuse(no, ok, keep=None):
    for r in no:
        print("REFUSED %s: %s" % r)
        if os.environ.get("GITHUB_ACTIONS"): print("::error title=Refused %s::%s" % (r.rule, r.text.replace("%", "%25").replace("\n", " ")))     # GitHub keeps these with the commit, and measure.py counts them
    if keep: keep("refused" if no else "passed", sorted({r.rule for r in no}))
    if not no: print(ok)
    return 1 if no else 0
def event(list_path, what, items, rules=(), text=""):
    """One line, only ever added: what was handed out, refused, merged or dropped. No commit shows it, so it can't be found again later."""
    with open(os.path.join(os.path.dirname(os.path.abspath(list_path)), "events.jsonl"), "a", encoding="utf-8") as fh:
        fh.write(json.dumps(dict(at=dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"), what=what, pieces=sorted(items), rules=list(rules), text=text), ensure_ascii=False) + "\n")
def main(argv):
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter); p.add_argument("cmd"); p.add_argument("args", nargs="*")
    for o, d in (("base", "origin/main"), ("head", "HEAD"), ("github", None), ("list", None), ("plans", None), ("flare", None), ("since", None), ("json", None), ("repo", "abmorrill4/house-style")): p.add_argument("--" + o, default=d)
    p.add_argument("--look", action="store_true", help="show a brief without writing down that it was handed out"); p.add_argument("-n", type=int, default=3); a = p.parse_args(argv); need = lambda v, what: v or cant("say " + what); passes = lambda: flare_passes(a.flare)
    if a.cmd == "check":
        if a.head == "HEAD" and git("status", "--porcelain", "--untracked-files=normal").strip(): cant("there are changes that aren’t committed, and only commits are checked")
        return refuse(check(a.base, a.head, runs_from(a.github, a.repo))[0], "The record holds." if a.github else "The record holds. Whether the cases failed first on GitHub wasn’t read: add --github api")
    if a.cmd == "open-again":
        made, clash, *_ = opened(sha(a.base)) if frozen(a.base) else cant("main isn’t frozen"); print("git restore --source=%s --staged --worktree -- src styleguide tools tests corpus ref installer changes Directory.Build.props" % made)
        [print("Put both changes together by hand: " + p) for p in sorted(clash) if SHIPPED.match(p)]; return 0
    if a.cmd == "waits":
        w = all_waits(sha(a.head) or cant("no such commit")); [print("%4d %s" % (n, p)) for p, n in sorted(w.items(), key=lambda x: (-x[1], x[0]))]; print("%d fixed waits left in %d files" % (sum(w.values()), len(w))); return 0
    if a.cmd == "plan":
        with open(need(a.args and a.args[0], "which plan file"), encoding="utf-8") as fh: t = fh.read()
        items = a.args[1:] or list(dict.fromkeys(i for h in re.findall(r"^#+ (.*)$", t, re.M) for i in ITEM.findall(h)))
        return refuse([r for i in items for r in plan_ready(t, i)] or ([] if items else [R("plan", "the plan names no piece")]), "Ready: " + ", ".join(items))
    if a.cmd == "watch":
        w = watch(a.base, a.since, github_api(a.repo) if a.github == "api" else None, passes(), rows=read_list(a.list) if a.list else None, judged=let_in(a.list) if a.list else ())
        if a.json:
            with open(a.json, "w", encoding="utf-8") as fh: json.dump(w, fh, indent=1, ensure_ascii=False)
        print(w["words"]); [print("%s: %s" % x) for x in w["act"]]; [print("COULDN’T READ: " + x) for x in w["unread"]]
        return 1 if w["act"] else 2 if w["unread"] else 0
    if a.cmd == "numbers": print(json.dumps(numbers(a.base, a.since), indent=1, ensure_ascii=False)); return 0
    if a.cmd not in ("merge", "order", "brief", "next", "note"): p.error("no command called " + a.cmd)
    rows = read_list(need(a.list, "where the list is")); bad = problems(rows)
    if bad: return refuse(bad, "")
    if a.cmd == "note":
        if len(a.args) != 3 or a.args[0] not in rows or a.args[1] not in ("stopped", "passed on", "used"): cant("say which piece, then stopped, “passed on” or used, then why or how much")
        event(a.list, a.args[1], [a.args[0]], text=a.args[2]); print("Noted."); return 0
    if a.cmd == "merge":
        b = need(a.args and a.args[0], "which branch"); passes() if a.flare else cant("say where the Flare results are"); git("fetch", "-q", "--prune", "origin")
        with open(os.path.abspath(__file__), encoding="utf-8") as fh:
            if show("origin/main", "process/hs.py") != fh.read(): cant("this isn’t main’s copy of the tool. Bring in main first")
        group = [r for r in rows.values() if r["Branch"].strip() == b]; at = sha("origin/" + b) or cant("GitHub has no branch " + b)
        keep = lambda what, rules: event(a.list, "merge " + what, [r["Item"] for r in group] or [b], rules, at); both = set(changed("origin/main", at)) & set(changed(at, "origin/main"))
        no, rec = check("origin/main", at, None, group, passes(), shipped(rows)); undo = rec and rec["fields"]["Kind"] == ["revert"]
        if not group and not undo: no = [R("list", "no piece on the list has the branch " + b)]
        elif {p for p in both if sort_of(p) != "record"} and not undo: no.append(R("list", "main changed since in a file this changes too: %s. Bring in main, and let GitHub test the two together" % ", ".join(sorted(both)[:3])))
        elif run("merge-tree", "--write-tree", "origin/main", at).returncode: no.append(R("list", "it conflicts with main. Bring in main first"))
        return refuse(no, "Merge %s at exactly %s, and nothing newer. GitHub refuses if its own checks aren’t green." % (b, at), keep)
    if a.cmd == "order":
        late = {i for i, r in rows.items() if PAID in r["Waits for"] and not paid(sha(a.base) and a.base)}; rows = {i: r for i, r in rows.items() if i not in late}
        if late: print("%d pieces wait until Arthur allows paid AI, and aren’t counted here: %s" % (len(late), ", ".join(late)))
        o = order(rows); print("%d pieces in %d merges. The longest chain is %d merges, one after another:\n  %s" % (o["pieces"], o["merges"], len(o["chain"]), " > ".join(o["chain"])))
        print("%d merges change %s, so it takes at least that many rounds of merges." % (o["hot"][0][1], o["hot"][0][0])); print("Rounds needed, by number of builders:              %s\nThe same if no two pieces ever shared a file:     %s" % (o["rounds"], o["alone"]))
        print("%d merges name no files yet, so this is the best case.\nFiles most merges change: %s\nMerges most others wait for: %s" % (o["blank"], "; ".join("%s (%d)" % x for x in o["hot"]), "; ".join("%s (%d)" % x for x in o["after"]))); return 0
    plans = need(a.plans, "where the plans are")
    if a.cmd == "brief":
        i = need(a.args and a.args[0], "which piece"); no, t = brief(i, rows, plans, a.base); group = [x for x, r in rows.items() if x == i or r["Branch"].strip() and r["Branch"] == rows[i]["Branch"]]
        no += [R("list", "%s waits for %s, which isn’t merged" % (x, w)) for x in group for w in waits_on(rows[x]) if w in rows and w not in group and w not in shipped(rows) and w not in standing_records(a.base)]
        if not no and not a.look: event(a.list, "handed out", group)
        return refuse(no, t)
    done, ok, busy, heads = standing(rows, a.base, passes()); taken = set()
    for b in set(busy.values()):
        if b in heads: taken |= set(changed(a.base, "origin/" + b)) - NO_CLASH
    for i in busy: taken |= files_of(rows[i])
    if frozen(a.base): print("Main is frozen for an urgent release, so nothing starts."); return 1
    ready = ready_in(plans, rows, a.base); pick, why = choose(rows, done, ok, busy, taken, ready, max(0, a.n - len(set(busy.values()))), bad_nights(passes()) >= 2)
    print("Under way: " + (", ".join(sorted(busy)) or "nothing")); [print("START %s on %s: %s" % (", ".join(g), rows[g[0]]["Branch"].strip(), "; ".join(rows[i]["Title"] for i in g))) for g in pick]
    in_plan = collections.defaultdict(list)
    for i in rows: in_plan[(plan_for(plans, i, rows[i].get("Plan") or "")[0] or "")[:2]].append(i)
    for g, items in sorted(in_plan.items()):
        if g and {i in ok for i in items if paid(a.base) or PAID not in rows[i]["Waits for"]} == {True} and not re.search(r"^- Tried group %s\b" % g, show(a.base, LOG) or "", re.M): print("FINISHED group %s: have it tried as a whole, look back, and add “- Tried group %s <date>” to the log" % (g, g))
    blocks = collections.Counter(x for w in why.values() if w.startswith("waits for") for x in ITEM.findall(w)); rest = collections.Counter(re.sub(r"^(waits for|same file).*", r"\1 …", re.sub(r"^\S+: ", "", w)) for w in why.values())
    for t, n in rest.most_common(): print("%4d %s" % (n, t))
    free = [i for i in rows if i in why and all(w in ok for w in waits_on(rows[i]))]; plan = [i for i in free if ready(i)]; yes = [i for i in free if not rows[i]["Approved by (his message)"].strip()]
    for what, items in (("No ready plan", plan), ("Not approved", yes)):
        if items: print("%s, with nothing else in the way: %s" % (what, ", ".join(items)))
    if blocks: print("Holding up the most: " + ", ".join("%s (%d)" % x for x in sorted(blocks.items(), key=lambda x: (-x[1], x[0]))[:6]))
    return 0 if pick else 1
if __name__ == "__main__":
    for s in (sys.stdout, sys.stderr): s.reconfigure(encoding="utf-8", errors="replace")
    try: sys.exit(main(sys.argv[1:]))
    except CantCheck as e: print("COULDN’T CHECK, so stop: %s" % e); sys.exit(2)
    except SystemExit: raise
    except BrokenPipeError: os._exit(2)
    except BaseException as e: print("COULDN’T CHECK, so stop: the tool itself failed, %s: %s" % (type(e).__name__, e)); sys.exit(2)
