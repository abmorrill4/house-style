#!/usr/bin/env python3
"""Good and bad cases for hs.py, on throwaway repositories. Every rule has a change it must refuse. Run: python3 process/test_hs.py"""
import concurrent.futures as cf, contextlib, datetime as dt, io, os, shutil, subprocess, sys, tempfile, unittest
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import ast, hs

# Every place in hs.py that can refuse needs a case that only that place refuses. FIRED notes which line made each reason.
FIRED, Reason = [], hs.R
def noting(rule, text):
    f = sys._getframe(1)
    while f.f_code.co_name == "<lambda>": f = f.f_back
    FIRED.append((rule, f.f_lineno)); return Reason(rule, text)
hs.R = noting
def places():
    with open(hs.__file__, encoding="utf-8") as fh: t = ast.parse(fh.read())
    inner = {id(n) for l in ast.walk(t) if isinstance(l, ast.Lambda) for n in ast.walk(l)}
    return {n.lineno for n in ast.walk(t) if id(n) not in inner and isinstance(n, ast.Call) and isinstance(n.func, ast.Name) and n.func.id in ("say", "R") and n.args and not (isinstance(n.args[0], ast.Name))}

BOOK = "# House Style playbook\nVersion 3\n"
LOG = "# Log\n\nLooked back 2026-12-30 at 0000000\n"
OLD = "Piece: 0.1\nKind: fix\nPlaybook: 3\nPlan: none, small fix\nCases: 0000000\nCompared: not needed\nSecurity look: not needed\nFlare: none, no window\nFault: #1 | old copy used | writer | cases | before | nothing: one-off\n\n"
LOOK = "\n\n## Look 1\nBy: a new agent\nTried: six inputs\nBroke on purpose: the new line\nNot checked: Flare\n"

class Repo:
    made = None                                                                  # built once, then copied for each case
    def __init__(self):
        self.d = tempfile.mkdtemp(); os.chdir(self.d)
        if Repo.made: shutil.copytree(Repo.made[0], self.d, dirs_exist_ok=True); self.base = Repo.made[1]; return
        self.g("init", "-q", "-b", "main"); self.g("config", "user.email", "t@example.com"); self.g("config", "user.name", "t")
        self.put("process/playbook.md", BOOK); self.put("process/log.md", LOG); self.put("CLAUDE.md", "short\n")
        self.put("tests/e2e/tests/old.ps1", "Start-Sleep 2\n"); self.put("tests/e2e/tests/lint-menu.ps1", "x\n"); self.put("src/FlareAI.Flare/A.cs", "class A {}\n")
        self.put("process/hs.py", "tool\n"); self.put("process/test_hs.py", "tests\n"); self.put("docs/a.md", "a\n"); self.put("process/records/old.md", OLD); self.put("tests/Old.cs", "Fact old\n"); self.base = self.save("start"); self.g("tag", "v0.9.0"); self.g("update-ref", "refs/remotes/origin/main", "HEAD")
        keep = tempfile.mkdtemp(); shutil.copytree(self.d, keep, dirs_exist_ok=True); Repo.made = (keep, self.base)
    def g(self, *a): return subprocess.run(["git", *a], capture_output=True, text=True, check=True).stdout.strip()
    def put(self, p, t):
        os.makedirs(os.path.dirname(p) or ".", exist_ok=True)
        with open(p, "w", encoding="utf-8") as fh: fh.write(t)
    def save(self, m="x", at=None):
        self.g("add", "-A"); hs.TREES.clear(); hs.ADDED.clear(); env = dict(os.environ, **({"GIT_AUTHOR_DATE": at, "GIT_COMMITTER_DATE": at} if at else {}))
        subprocess.run(["git", "commit", "-qm", m, "--allow-empty"], check=True, env=env); return self.g("rev-parse", "HEAD")
    def record(self, body=LOOK, drop=(), extra="", **f):
        v = {"Piece": "9.3", "Kind": "feature", "Playbook": "3", "Plan": "04", "Cases": self.cases, "Compared": "not needed", "Look": self.code + ", serious 0, other 0", "Security look": "not needed", "Flare": "lint-menu", **({"Fault": "#2 | old copy used | Flare | cases | #12 | test: a row in odd topics"} if f.get("Kind") == "fix" else {})}
        v.update({k.replace("_", " "): x for k, x in f.items()})
        self.put("process/records/piece.md", "\n".join("%s: %s" % kv for kv in v.items() if kv[0] not in drop) + extra + body)
    def feature(self, src="src/FlareAI.Flare/A.cs", text="class A { int b; }\n", branch="piece"):
        self.g("switch", "-qc", branch); self.put("tests/ATests.cs", "Fact one\nFact two\n"); self.cases = self.save("cases")
        self.put(src, text); self.code = self.save("code"); return self
    def check(self, github=None, rows=None, passes=None, gone=()): self.save("record"); return hs.check("origin/main", "HEAD", github, rows, passes, gone)[0]
    def main(self): self.g("update-ref", "refs/remotes/origin/main", "main"); return self.g("rev-parse", "main")
    def merge(self, branch="piece"): self.g("switch", "-q", "main"); self.g("merge", "-q", "--no-ff", "-m", "Merge " + branch, branch); return self.main()

class Check(unittest.TestCase):
    def setUp(self): self.r = Repo()
    def refuses(self, rule, no=None, only=True):
        no = self.r.check() if no is None else no; rules = {x.rule for x in no}
        self.assertIn(rule, rules, no)
        if only: self.assertEqual({rule}, rules, no)
    def test_good_feature_passes(self): self.r.feature().record(); self.assertEqual([], self.r.check())
    def test_documents_need_no_record(self): self.r.g("switch", "-qc", "d"); self.r.put("docs/a.md", "b\n"); self.assertEqual([], self.r.check())
    def test_branch_from_before_the_new_playbook(self): r = self.r; r.feature().record(Playbook="4"); r.save(); r.g("switch", "-q", "main"); r.put("process/playbook.md", BOOK.replace("3", "4")); r.save(); r.main(); r.g("switch", "-q", "piece"); self.refuses("playbook")
    def test_guide_too_long(self): self.r.feature(src="CLAUDE.md", text="word " * 2500); self.r.record(Kind="tooling"); self.refuses("size")
    def test_replanned_without_the_belief(self): self.r.feature(); self.r.record(Replanned=self.r.code + ", smaller steps"); self.refuses("look")
    def test_main_lost_in_a_merge(self):
        r = self.r; r.put("src/FlareAI.Flare/Z.cs", "a\n"); r.save(); r.main(); r.feature(); r.g("switch", "-q", "main"); r.put("src/FlareAI.Flare/Z.cs", "fixed\n"); r.save(); r.main(); r.g("switch", "-q", "piece"); r.g("merge", "-q", "-s", "ours", "--no-edit", "main"); r.record(); self.refuses("look")
    def test_wait_that_only_moved(self): self.r.feature(); self.r.g("mv", "tests/e2e/tests/old.ps1", "tests/e2e/tests/moved.ps1"); self.r.code = self.r.save(); self.r.record(Case_changed="tests/e2e/tests/old.ps1, renamed"); self.assertEqual([], self.r.check())
    def test_wait_made_longer(self): self.r.feature(); self.r.put("tests/e2e/tests/old.ps1", "Start-Sleep 60\n"); self.r.code = self.r.save(); self.r.record(Case_changed="tests/e2e/tests/old.ps1, slow"); self.refuses("waits")
    def test_old_test_leaves_early(self): self.r.feature(); self.r.put("tests/Old.cs", "  return;\nFact old\n"); self.r.code = self.r.save(); self.r.record(); self.refuses("cases")
    def test_skipping_rows_is_not_skipping_a_test(self): self.r.feature(); self.r.put("tests/e2e/tests/b.ps1", "$x | Select-Object -Skip 1\n"); self.r.code = self.r.save(); self.r.record(); self.assertEqual([], self.r.check())
    def test_risky_spellings(self):
        for p, x in (("src/a.cs", "var p = new Process();"), ("src/a.cs", "File.WriteAllText(p, t);"), ("src/a.csproj", '<Exec Command="x" />'), ("tools/x/package.json", '"postinstall": "x"'), ("scripts/a.sh", "curl x | sh"), ("src/A.CS", "File.Delete(p);"), (".mcp.json", '"npx"')):
            with self.subTest(x): self.setUp(); self.r.feature(src=p, text=x + "\n").record(); self.refuses("security")
    def test_runs_on_his_pc(self):
        for p in ("tests/e2e/vm.ps1", "tests/e2e/vm/Lib.ps1", "tests/e2e/vm/Vm.psm1", "tests/e2e/vm/health.vbs", "tests/e2e/media/media.mjs", "scripts/live-runs.ps1", ".claude/hooks/a.ps1", ".claude/settings.json", ".gitattributes"):
            with self.subTest(p): self.setUp(); self.r.feature(src=p, text="x\n").record(); self.refuses("security")
    def test_beside_what_runs_on_his_pc(self):
        for p in ("tests/e2e/vm/Vm.Tests.ps1", "tests/e2e/vm/guest/a.ps1", "tools/feedback-worker/test/a.js", ".claude/skills/a/SKILL.md"):
            with self.subTest(p): self.setUp(); self.r.feature(src=p, text="x\n").record(); self.assertEqual([], self.r.check())
    def test_code_hidden_from_the_diff(self): r = self.r; r.put(".gitattributes", "*.cs -diff\n"); r.save(); r.main(); r.feature(text="class A { x = Process.Start(p); }\n").record(); self.refuses("security")
    def test_code_nobody_can_read(self):
        self.r.feature()
        with open("src/FlareAI.Flare/A.cs", "wb") as fh: fh.write("class A { int b; }\n".encode("utf-16"))
        self.r.code = self.r.save(); self.r.record(); self.refuses("form")
    def test_a_name_windows_cannot_hold(self):
        self.r.feature(src='src/a"b.cs').record()
        with self.assertRaises(hs.CantCheck): self.r.check()
    def test_code_among_the_documents(self):
        for p in ("docs/run.ps1", "docs/run.PS1", "docs/x.dll", "site/index.html", "site/Setup.exe", "docs-site/public/x.html", "docs-site/src/content/docs/x.mjs", "site/x.svg", "docs/testing/TEST-DESIGN.md"):
            with self.subTest(p): self.setUp(); self.r.g("switch", "-qc", "d"); self.r.put(p, "x\n"); self.refuses("form")
    def test_readme_among_the_tests(self): self.r.g("switch", "-qc", "d"); self.r.put("tests/e2e/README.md", "x\n"); self.assertEqual([], self.r.check())
    def test_a_folder_of_changed_cases(self):
        r = self.r; r.put("tests/e2e/tests/ai.recording/a.body", "a\n"); r.save(); r.main(); r.feature(); r.put("tests/e2e/tests/ai.recording/a.body", "b\n"); r.code = r.save()
        r.record(Case_changed="tests/e2e/tests/ai.recording/, recorded again"); self.assertEqual([], r.check()); r.record(Case_changed="tests/e2e/tests/, tidied"); self.refuses("cases")
    def test_no_paid_ai_taken_out(self):
        r = self.r; r.put("process/log.md", LOG + "Paid AI allowed 2026-12-30: $5\nNo paid AI 2026-12-31\n"); r.save(); r.main(); r.feature(src="process/log.md", text=LOG + "Paid AI allowed 2026-12-30: $5\n"); r.record(); self.refuses("arthur")
    def went_back(self, *keep):
        """main has a finished feature that no release holds, and the urgent branch takes it out before its fix."""
        r = self.r; r.g("tag", "v1.0.0"); r.put("tests/Old.cs", "Fact other\n"); r.put("tests/New.cs", "Fact new\n"); r.put("src/FlareAI.Flare/N.cs", "x = Process.Start(p);\n"); r.put("scripts/a.ps1", "Start-Process b\n"); r.put("changes/n.md", "new\n"); getattr(self, "both", 0) and r.put("src/FlareAI.Flare/A.cs", self.both if isinstance(self.both, str) else "class A { int c; }\n"); r.save(); r.main(); r.g("tag", "unreleased")
        r.g("switch", "-qc", "urgent"); r.g("restore", "--source=v1.0.0", "--staged", "--worktree", "--", "src", "tests", "changes"); [r.g("restore", "--source=main", "--staged", "--worktree", "--", p) for p in keep]; r.put("tests/ATests.cs", "Fact one\n"); r.cases = r.save()
        r.put("src/FlareAI.Flare/A.cs", "class A { int b; }\n"); r.put("changes/fix.md", "fix\n"); r.put("process/log.md", LOG + "Frozen 2026-12-31\n"); r.code = r.save(); self.urgent_record()
    def urgent_record(self): self.r.record(Kind="release", Arthur="2026-12-31, “Yes”", Fault="#2 | wrong about good text | writer | cases | #12 | test: a row")
    def test_urgent_release_goes_back_first(self): self.went_back(); self.assertEqual([], self.r.check())
    def test_urgent_release_that_also_changes_an_old_test(self): self.went_back(); self.r.put("tests/Old.cs", "Fact bent\n"); self.r.code = self.r.save(); self.urgent_record(); self.refuses("cases")
    def test_urgent_release_that_keeps_unreleased_work(self): self.went_back("src/FlareAI.Flare/N.cs"); self.refuses("form")
    def test_urgent_release_that_undoes_a_script(self): self.went_back(); self.r.g("rm", "-q", "scripts/a.ps1"); self.r.code = self.r.save(); self.urgent_record(); self.refuses("security")
    def forward(self, *back, mix=None, log=LOG + "Frozen 2026-12-31\nOpen again 2026-12-31\n"):
        r = self.r; self.went_back(); r.save(); r.merge("urgent"); r.g("switch", "-qc", "forward"); [r.g("restore", "--source=main^1", "--staged", "--worktree", "--", p) for p in back]; mix and r.put("src/FlareAI.Flare/A.cs", mix); r.put("process/log.md", log); r.cases = "none, brings merged work back"; r.code = r.save()
        r.record(Kind="release", Arthur="2026-12-31, “Yes”"); os.replace("process/records/piece.md", "process/records/forward.md"); r.g("checkout", "main", "--", "process/records/piece.md"); return r.check()
    NEW = ("changes/n.md", "src/FlareAI.Flare/N.cs", "tests/Old.cs", "tests/New.cs")
    def test_open_again(self): self.assertEqual([], self.forward(*self.NEW))
    def test_open_again_that_drops_the_fix(self): self.refuses("form", self.forward("src"  , *self.NEW))
    def test_open_again_that_leaves_work_out(self): self.refuses("form", self.forward(*self.NEW[:1], *self.NEW[2:]))
    def test_open_again_that_keeps_only_the_fix_in_a_shared_file(self): self.both = True; self.refuses("form", self.forward(*self.NEW))
    def test_open_again_with_both_changes_in_a_shared_file(self): self.both = True; self.assertEqual([], self.forward(*self.NEW, mix="class A { int b; int c; }\n"))
    def test_open_again_that_puts_the_old_file_back(self): self.both = True; self.refuses("form", self.forward(*self.NEW, mix="class A {}\n"))
    def test_open_again_after_a_fix_that_main_had(self): self.both = "class A { int b; }\n"; self.assertEqual([], self.forward(*self.NEW))
    def test_open_again_with_work_changed_on_the_way(self): r = self.r; self.forward(*self.NEW); r.put("tests/New.cs", "Fact new\nFact bent\n"); r.code = r.save(); r.record(Kind="release", Arthur="2026-12-31, “Yes”"); os.replace("process/records/piece.md", "process/records/forward.md"); r.g("checkout", "main", "--", "process/records/piece.md"); self.refuses("form")
    def test_the_command_for_opening_again(self):
        self.forward(*self.NEW); self.assertEqual(0, hs.main(["open-again", "--base", "origin/main"]))
    def test_an_urgent_release_that_main_overtook(self): r = self.r; self.went_back(); r.save(); r.g("switch", "-q", "main"); r.put("src/Late.cs", "late\n"); r.save(); r.main(); r.g("switch", "-q", "urgent"); self.refuses("form")
    def test_both_changes_joined_by_hand(self):
        r = self.r; say = lambda t: (r.put("src/J.cs", t), r.save())[1]; made = say("one\n<<<<<<< a\nx\n=======\ny\n>>>>>>> b\ntwo\nthree\n")
        for text, ok in (("one\nx y\ntwo\nthree\n", True), ("one\ntwo\nthree\n", True), ("one\nx y\nthree\n", False), ("one\nx y\nthree\ntwo\n", False), ("one\nx y\ntwo\nback again\nthree\n", False), ("one\nx y\n||||||| c\ntwo\nthree\n", False), ("one\n<<<<<<< a\nx y\ntwo\nthree\n", False)): self.assertEqual(ok, hs.joined(made, say(text), "src/J.cs"), text)
    def test_many_joins_between_lines_that_repeat(self): row = "<row />\n"; parts = [row * 20] * 31; self.assertTrue(hs.in_order("x\n".join(parts), parts)); self.assertFalse(hs.in_order("x\n".join(parts)[:-1] + "y\n", parts))
    def test_joining_agrees_with_trying_every_way(self):
        import itertools
        def slow(t, parts): return t == parts[0] if len(parts) == 1 else t.startswith(parts[0]) and any(slow(t[i:], parts[1:]) if len(parts) > 2 else t[i:] == parts[1] for i in range(len(parts[0]), len(t) + 1) if not i or t[i - 1] == "\n")
        words = ["".join(w) for n in range(3) for w in itertools.product(("a\n", "b\n"), repeat=n)]; texts = ["".join(w) for n in range(6) for w in itertools.product(("a\n", "b\n"), repeat=n)]
        for parts in [x for n in (1, 2, 3) for x in itertools.product(words, repeat=n)]:
            for t in texts: self.assertEqual(slow(t, parts), hs.in_order(t, parts), (t, parts))
    def test_the_plan_the_list_names_comes_first(self):
        d = tempfile.mkdtemp()
        for n in ("07-old", "21-new"): open("%s/%s.md" % (d, n), "w").write("## 9.3 A piece\ntext\n")
        self.assertEqual(["21-new.md", "07-old.md"], [hs.plan_for(d, "9.3", x)[0] for x in ("21", "")])
    def test_open_again_without_the_new_note(self): self.refuses("form", self.forward(*self.NEW[1:]))
    def test_urgent_release_that_keeps_a_note(self): self.went_back("changes/n.md"); self.refuses("form")
    def test_open_again_without_the_note(self): self.refuses("form", self.forward("changes", *self.NEW))
    def test_second_urgent_fix(self, log="", back=(), rule=None):
        r = self.r; self.went_back(); r.save(); r.merge("urgent"); r.g("switch", "-qc", "second"); r.put("tests/BTests.cs", "Fact two\n"); r.cases = r.save(); r.put("src/FlareAI.Flare/B.cs", "class B { int b; }\n"); r.put("process/log.md", LOG + "Frozen 2026-12-31\n" + log); r.put("changes/b.md", "two\n"); r.code = r.save()
        self.urgent_record(); os.replace("process/records/piece.md", "process/records/second.md"); r.g("checkout", "main", "--", "process/records/piece.md"); self.refuses(rule) if rule else self.assertEqual([], r.check())
    def test_second_freeze(self): self.test_second_urgent_fix(log="Frozen 2027-01-01\n", rule="form")
    def test_open_again_after_two_fixes(self, *drop, ok=True):
        r = self.r; self.test_second_urgent_fix(); r.merge("second"); r.g("switch", "-qc", "forward"); [r.g("restore", "--source=unreleased", "--staged", "--worktree", "--", p) for p in self.NEW]; [r.g("rm", "-q", p) for p in drop]; r.put("process/log.md", LOG + "Frozen 2026-12-31\nOpen again 2026-12-31\n"); r.cases = "none, brings merged work back"; r.code = r.save()
        r.record(Kind="release", Arthur="2026-12-31, “Yes”"); os.replace("process/records/piece.md", "process/records/forward.md"); r.g("checkout", "main", "--", "process/records/piece.md"); self.assertEqual([], r.check()) if ok else self.refuses("form")
    def test_open_again_that_drops_the_second_fix(self): self.test_open_again_after_two_fixes("src/FlareAI.Flare/B.cs", ok=False)
    def test_a_tag_that_looks_like_main(self): r = self.r; r.feature(text="class A { x = Process.Start(p); }\n").record(); r.save(); r.g("tag", "origin/main"); self.refuses("security")
    def test_a_binary(self): self.r.feature(src="src/x.dll", text="x\n").record(); self.refuses("security")
    def test_script_on_the_home_site(self): self.r.g("switch", "-qc", "d"); self.r.put("site/a.js", "x\n"); self.refuses("form")
    def test_record_saved_by_windows(self):
        self.r.feature().record(); p = "process/records/piece.md"
        with open(p, encoding="utf-8") as fh: x = fh.read()
        with open(p, "w", encoding="utf-8-sig", newline="") as fh: fh.write(x.replace("\n", "\r\n"))
        self.assertEqual([], self.r.check())
    def test_level_is_missing(self): self.refuses("fault", self.fix("#2 | wrong about good text | Flare | cases | #12 | reworded the skill"))
    def test_words_again_with_a_reason(self): self.assertEqual([], self.fix("#2 | old copy used | Flare | cases | #12 | words: said twice, because only a person can see it"))
    def test_tool_change_with_its_cases_first(self):
        r = self.r; r.g("switch", "-qc", "piece"); r.put("process/test_hs.py", "tests\nmore\n"); r.cases = r.save(); r.put("process/hs.py", "new\n"); r.code = r.save(); r.record(Kind="tooling"); self.assertEqual([], r.check())
    def test_empty_branch(self): self.r.g("switch", "-qc", "d"); self.refuses("form")
    def test_no_record(self): self.r.feature(); self.refuses("form")
    def test_two_records(self): self.r.feature().record(); self.r.put("process/records/other.md", "Piece: 1.1\n\n"); self.refuses("form")
    def test_missing_field(self): self.r.feature().record(drop=("Flare",)); self.refuses("form")
    def test_unreadable_line(self): self.r.feature().record(extra="\nLooks fine to me"); self.refuses("form")
    def test_unknown_kind(self): self.r.feature().record(Kind="quick one"); self.refuses("form")
    def test_old_playbook(self): self.r.feature().record(Playbook="2"); self.refuses("playbook")
    def test_no_cases_for_a_feature(self): self.r.feature().record(Cases="none, it is obvious"); self.refuses("cases")
    def test_cases_from_main(self): self.r.feature().record(Cases=self.r.base); self.refuses("cases")
    def test_cases_commit_without_a_case(self): r = self.r; r.g("switch", "-qc", "p"); r.put("CLAUDE.md", "x\n"); r.cases = r.save(); r.put("src/FlareAI.Flare/A.cs", "y\n"); r.code = r.save(); r.record(); self.refuses("cases")
    def test_code_before_cases(self): self.r.feature(); self.r.put("tests/B.cs", "Fact\n"); self.r.cases = self.r.code = self.r.save(); self.r.record(); self.refuses("cases")
    def test_stub_before_cases_is_fine(self):
        r = self.r; r.g("switch", "-qc", "p"); r.put("tests/ATests.cs", "Fact\n"); r.put("src/FlareAI.Flare/B.cs", "void B() { throw new NotImplementedException(); }\n"); r.cases = r.save()
        r.put("src/FlareAI.Flare/B.cs", "void B() { Do(); }\n"); r.code = r.save(); r.record(); self.assertEqual([], r.check())
    def test_case_bent_afterwards(self): self.r.feature(); self.r.put("tests/ATests.cs", "Fact one\n"); self.r.code = self.r.save(); self.r.record(); self.refuses("cases")
    def test_case_changed_with_a_reason(self): self.r.feature(); self.r.put("tests/ATests.cs", "Fact one\n"); self.r.code = self.r.save(); self.r.record(Case_changed="tests/ATests.cs, two was wrong about Flare"); self.assertEqual([], self.r.check())
    def test_cases_never_failed(self): self.r.feature().record(); self.refuses("cases", self.r.check(lambda c: [{"name": "test (1)", "conclusion": "success"}]))
    def test_cases_run_was_cancelled(self): self.r.feature().record(); self.refuses("cases", self.r.check(lambda c: [{"name": "test (1)", "conclusion": "cancelled"}]))
    def hub(self, cases="fs", main="ss", extra=()):
        say = lambda v: [{"name": "test (%d)" % i, "conclusion": {"f": "failure", "s": "success"}[x]} for i, x in enumerate(v)]
        return lambda c: say(main) + [dict(e, conclusion="success") for e in extra] if c == self.r.base else say(cases) + list(extra)
    def test_cases_did_not_compile(self): self.r.feature().record(); self.refuses("cases", self.r.check(self.hub("ffff", "ssss")))
    def test_only_a_job_that_main_fails_too(self): self.r.feature().record(); self.refuses("cases", self.r.check(self.hub("fs", "fs")))
    def test_only_the_docs_job_failed(self): self.r.feature().record(); self.refuses("cases", self.r.check(self.hub("ss", "ss", [{"name": "docs", "conclusion": "failure"}])))
    def test_only_the_record_check_failed(self): self.r.feature().record(); self.refuses("cases", self.r.check(lambda c: [{"name": "test (1)", "conclusion": "success"}, {"name": "process", "conclusion": "failure"}]))
    def test_cases_failed_first(self): self.r.feature().record(); self.assertEqual([], self.r.check(self.hub()))
    def test_nobody_looked(self): self.r.feature().record(drop=("Look",)); self.refuses("look")
    def test_last_look_was_serious(self): self.r.feature().record(Look=self.r.code + ", serious 1, other 0", body=LOOK + "- serious: loses text, shown by: a b\n"); self.refuses("look")
    def test_serious_without_its_input(self): self.r.feature().record(Look=self.r.code + ", serious 1, other 0", body=LOOK + "- serious: loses text\n"); self.refuses("look")
    def test_serious_without_its_input_even_after_another_look(self): c = self.r.feature().code; self.r.record(Look="%s, serious 1, other 0\nLook: %s, serious 0, other 0" % (c, c), body=LOOK + "- serious: loses text\n" + LOOK.replace("Look 1", "Look 2")); self.refuses("look")
    def test_look_nobody_can_read(self): c = self.r.feature().code; self.r.record(Look="%s, serious 0, other 0\nLook: looks fine" % c); self.refuses("look")
    def test_builder_looked_at_their_own(self): self.r.feature().record(body=LOOK.replace("By: a new agent", "By: the builder")); self.refuses("look")
    def test_look_form_half_empty(self): self.r.feature().record(body=LOOK.replace("Broke on purpose: the new line\n", "")); self.refuses("look")
    def test_code_changed_after_the_look(self): self.r.feature(); old = self.r.code; self.r.put("src/FlareAI.Flare/A.cs", "class A { int c; }\n"); self.r.save(); self.r.code = old; self.r.record(); self.refuses("look")
    def test_main_moved_after_the_look(self):
        r = self.r; r.feature(); r.g("switch", "-q", "main"); r.put("src/FlareAI.Flare/Z.cs", "z\n"); r.save(); r.g("update-ref", "refs/remotes/origin/main", "HEAD"); r.g("switch", "-q", "piece"); r.g("merge", "-q", "--no-edit", "main"); r.record(); self.assertEqual([], r.check())
    def test_second_look_clears_it(self):
        r = self.r; r.feature(); one = r.code; r.put("src/FlareAI.Flare/A.cs", "class A { int fixed; }\n"); two = r.save()
        r.record(Look="%s, serious 1, other 0\nLook: %s, serious 0, other 0" % (one, two), body=LOOK + "- serious: loses text, shown by: a b\n" + LOOK.replace("Look 1", "Look 2")); self.assertEqual([], r.check())
    def test_three_serious_looks(self):
        r = self.r; r.feature(); s = "- serious: x, shown by: y\n"; body = "".join(LOOK.replace("Look 1", "Look %d" % i) + (s if i < 4 else "") for i in (1, 2, 3, 4))
        r.record(Look="\nLook: ".join([r.code + ", serious 1, other 0"] * 3 + [r.code + ", serious 0, other 0"]), body=body); self.refuses("look")
    def test_starts_a_program(self): self.r.feature(text="class A { x = Process.Start(p); }\n").record(); self.refuses("security")
    def test_security_look_done(self): self.r.feature(text="class A { x = Process.Start(p); }\n"); self.r.record(Security_look=self.r.code + ", clean"); self.assertEqual([], self.r.check())
    def test_security_details_in_public(self): self.r.feature().record(Security_look="found a hole in x"); self.refuses("security")
    def test_updater_without_arthur(self): self.r.feature(src="src/FlareAI.Core/Update/U.cs"); self.r.record(Security_look=self.r.code + ", clean"); self.refuses("arthur")
    def test_arthur_cannot_be_skipped(self): self.r.feature(src="src/FlareAI.Core/Update/U.cs"); self.r.record(Security_look=self.r.code + ", clean", Skipped="arthur, in a hurry"); self.refuses("arthur", only=False)
    def test_shared_reading_not_compared(self): self.r.feature(src="src/FlareAI.Core/Style/T.cs").record(); self.refuses("compared")
    def test_skipped_openly(self): self.r.feature(src="src/FlareAI.Core/Style/T.cs").record(Skipped="compared, a comment only"); self.assertEqual([], self.r.check())
    def test_live_test_that_is_not_there(self): self.r.feature().record(Flare="lint-moon"); self.refuses("flare")
    def test_new_sleep(self): self.r.feature(src="tests/e2e/tests/new.ps1", text="Start-Sleep 5\n").record(); self.refuses("waits")
    def test_new_sleep_that_is_the_point(self): self.r.feature(src="tests/e2e/tests/new.ps1", text="Start-Sleep 5  # pacing: the clip shows typing\n").record(); self.assertEqual([], self.r.check())
    def test_tool_without_its_cases(self): self.r.feature(src="process/hs.py", text="new\n"); self.r.record(Kind="tooling"); self.refuses("tool")
    def test_playbook_too_long(self): self.r.feature(src="process/playbook.md", text=BOOK + "x\n" * 200); self.r.record(Kind="tooling"); self.refuses("size")
    def test_skill_too_long(self): self.r.feature(src=".claude/skills/a/SKILL.md", text="process/playbook.md\n" + "x\n" * 100); self.r.record(Kind="tooling"); self.refuses("size")
    def fix(self, line): self.r.feature().record(Kind="fix", Fault=line); return self.r.check()
    def test_fix_teaches_nothing(self): self.r.feature().record(Kind="fix", drop=("Fault",)); self.refuses("fault")
    def test_fix_with_its_line(self): self.assertEqual([], self.fix("#2 | wrong about good text | Flare | cases | #12 | test: a row in odd topics"))
    def test_private_fault(self): self.assertEqual([], self.fix("private | path or limit not checked | look | security look | not known | words: the look asks for it"))
    def test_cause_not_on_the_list(self): self.refuses("fault", self.fix("#2 | bad luck | Flare | cases | #12 | test: a row"))
    def test_fault_does_not_say_where_it_came_from(self): self.refuses("fault", self.fix("#2 | wrong about good text | Flare | cases | someone | test: a row"))
    def test_fault_line_half_empty(self): self.refuses("fault", self.fix("#2 | wrong about good text | Flare | cases"))
    def test_same_cause_twice_and_nothing_changes(self): self.refuses("fault", self.fix("#2 | old copy used | Flare | cases | #12 | nothing: because it is rare"))
    def test_same_cause_twice_and_put_off(self): self.refuses("fault", self.fix("#2 | old copy used | Flare | cases | #12 | words: to do"))
    def test_two_faults_in_one_fix(self): self.refuses("fault", self.fix("#2 | wrong about good text | Flare | cases | #12 | test: a row\nFault: #3 | bad luck | Flare | cases | #12 | test: a row"))
    def test_record_of_another_change(self): self.r.feature().record(); self.r.put("process/records/old.md", "x\n"); self.refuses("form")
    def test_record_in_a_folder(self): self.r.feature().record(); self.r.put("process/records/a/b.md", "x\n"); self.refuses("form")
    def test_plan_not_named(self): self.r.feature().record(Plan="none, small fix"); self.refuses("form")
    def test_small_fix_without_a_plan(self): self.r.feature().record(Kind="fix", Plan="none, small fix"); self.assertEqual([], self.r.check())
    def test_tests_that_change_the_product(self): self.r.feature().record(Kind="tests"); self.refuses("form")
    def test_old_test_line_removed(self): self.r.feature(); self.r.put("tests/Old.cs", "Fact other\n"); self.r.code = self.r.save(); self.r.record(); self.refuses("cases")
    def test_old_test_deleted(self): self.r.feature(); os.remove("tests/Old.cs"); self.r.code = self.r.save(); self.r.record(); self.refuses("cases")
    def test_old_test_gets_a_line(self): self.r.feature(); self.r.put("tests/Old.cs", "Fact old\nFact new\n"); self.r.code = self.r.save(); self.r.record(); self.assertEqual([], self.r.check())
    def test_main_changed_an_old_test(self):
        r = self.r; r.feature(); r.g("switch", "-q", "main"); r.put("tests/Old.cs", "Fact other\n"); r.save(); r.main(); r.g("switch", "-q", "piece"); r.g("merge", "-q", "--no-edit", "main"); r.record(); self.assertEqual([], r.check())
    def test_skipped_test(self): self.r.feature(); self.r.put("tests/B.cs", "[Fact(Skip = \"later\")]\n"); self.r.code = self.r.save(); self.r.record(); self.refuses("cases")
    def test_line_from_a_diff_header_in_code(self): self.r.feature(text="class A {\n++ b/tests/x.cs\n-- a/tests/y.cs\nProcess.Start(p); }\n").record(); self.refuses("security")
    def test_risky_line_removed(self):
        r = self.r; r.put("src/FlareAI.Flare/A.cs", "File.Delete(x);\nsafe\n"); r.save(); r.main(); r.feature(text="safe\n").record(); self.refuses("security")
    def test_script_that_downloads(self): self.r.feature(src="scripts/get.py", text="requests.get(x)\nos.system(y)\n").record(); self.refuses("security")
    def test_file_mode_changed_after_the_look(self): self.r.feature(); self.r.g("update-index", "--chmod=+x", "src/FlareAI.Flare/A.cs"); self.r.g("commit", "-qm", "mode"); os.chmod("src/FlareAI.Flare/A.cs", 0o700); self.r.record(); self.refuses("look")
    def test_security_look_is_old(self): self.r.feature(text="class A { x = Process.Start(p); }\n"); old = self.r.code; self.r.put("src/FlareAI.Flare/A.cs", "class A { x = Process.Start(q); }\n"); self.r.code = self.r.save(); self.r.record(Security_look=old + ", clean"); self.refuses("security")
    def test_security_look_on_nothing(self): self.r.feature().record(Security_look="abcdef1, clean"); self.refuses("security")
    def test_installer_without_arthur(self): self.r.feature(src="installer/HouseStyle.iss", text="x\n"); self.r.record(Security_look=self.r.code + ", clean"); self.refuses("arthur")
    def test_installer_with_his_words(self): self.r.feature(src="installer/HouseStyle.iss", text="x\n"); self.r.record(Security_look=self.r.code + ", clean", Arthur="2026-12-31, “Yes, do it”"); self.assertEqual([], self.r.check())
    def test_look_cannot_be_skipped(self): self.r.feature().record(drop=("Look",), Skipped="look, tiny change"); self.refuses("look", only=False)
    def test_look_counts_do_not_match(self): self.r.feature().record(body=LOOK + "- Serious: loses text, shown by: a\n"); self.refuses("look")
    def test_look_on_another_branch(self): self.r.feature().record(Look=self.r.base + ", serious 0, other 0"); self.refuses("look")
    def test_replanned(self):
        r = self.r; r.feature(); s = "- serious: x, shown by: y\n"; one = r.code; r.put("src/FlareAI.Flare/A.cs", "class A { int n; }\n"); r.code = r.save(); body = "".join(LOOK.replace("Look 1", "Look %d" % i) + (s if i < 4 else "") for i in (1, 2, 3, 4)).replace("## Look 4", "## Look 4")
        body = body.rstrip("\n") + "\n- other: a name, shown by: reading\n"
        r.record(Look="\nLook: ".join([one + ", serious 1, other 0"] * 3 + [r.code + ", serious 0, other 1"]), body=body, Replanned=r.code + ", that Flare keeps the caret, a live test"); self.assertEqual([], r.check())
    def test_other_spellings_of_a_wait(self): self.r.feature(src="tests/e2e/tests/new.ps1", text="$h.WaitOne(500)\n").record(); self.refuses("waits")
    def undo(self, more=None):
        r = self.r; r.feature().record(); r.save(); m = r.merge(); r.g("switch", "-qc", "back"); r.g("revert", "-m", "1", "--no-edit", m)
        if more: r.put(*more)
        r.save(); v = "Piece: 9.3\nKind: revert\nPlaybook: 3\nPlan: none, small fix\nCases: none, a put back\nCompared: not needed\nSecurity look: not needed\nFlare: lint-menu\nReverts: %s\n\n" % m; r.put("process/records/back.md", v); return r.check()
    def test_exact_put_back(self): self.assertEqual([], self.undo())
    def test_put_back_with_something_extra(self): self.refuses("form", self.undo(("src/FlareAI.Flare/B.cs", "b\n")), only=False)
    def test_release_step_needs_arthur(self): self.r.feature().record(Kind="release"); self.refuses("arthur")
    def test_uncommitted_change_stops_the_check(self):
        self.r.feature().record(); self.r.save(); self.r.put("src/FlareAI.Flare/A.cs", "more\n"); self.assertEqual(2, subprocess.run([sys.executable, os.path.join(HERE, "hs.py"), "check"], capture_output=True).returncode)
    def row(self, **k): return [dict({"Item": "9.3", "Approved by (his message)": "cmsg", "Security": "none", "Needs a live run": "yes", "Kind": "feature", "Waits for": ""}, **{x.replace("_", " "): v for x, v in k.items()})]
    def test_list_agrees(self): self.r.feature().record(); self.assertEqual([], self.r.check(rows=self.row()))
    def test_not_approved(self): self.r.feature().record(); self.refuses("list", self.r.check(rows=self.row(**{"Approved by (his message)": ""})))
    def test_feature_approved_only_by_the_coordinator(self): self.r.feature().record(); self.refuses("list", self.r.check(rows=self.row(**{"Approved by (his message)": "coordinator"})))
    def test_list_wants_security(self): self.r.feature().record(); self.refuses("list", self.r.check(rows=self.row(Security="design: x")))
    def test_list_wants_flare(self): self.r.feature().record(Flare="none, no window"); self.refuses("list", self.r.check(rows=self.row()))
    def test_shared_part_approved_by_the_coordinator(self): self.r.feature().record(Kind="rework"); self.assertEqual([], self.r.check(rows=self.row(Kind="shared", **{"Approved by (his message)": "coordinator"})))
    def test_list_calls_it_a_feature(self): self.r.feature().record(Kind="rework"); self.refuses("list", self.r.check(rows=self.row()))
    def mixed(self): return self.row(Item="9.3") + self.row(Item="9.4", Kind="fix")
    def test_fix_inside_a_feature(self): self.r.feature().record(Piece="9.3, 9.4", Fault="#2 | wrong about good text | Flare | cases | #12 | test: a row"); self.assertEqual([], self.r.check(rows=self.mixed()))
    def test_fix_inside_a_feature_teaches_nothing(self): self.r.feature().record(Piece="9.3, 9.4"); self.refuses("list", self.r.check(rows=self.mixed()))
    def urgent(self, result):
        r = self.r; r.feature(); r.put("process/log.md", LOG + "Frozen 2026-12-31\n"); r.save(); r.record(Kind="release", Arthur="2026-12-31, “Yes”", Fault="#2 | wrong about good text | writer | cases | #12 | test: a row"); at = r.save(); return hs.check("origin/main", "HEAD", None, self.row(), [dict(commit=at, kind="merge", results={"lint-menu": result})])[0]
    def test_urgent_release_that_passed(self): self.assertEqual([], self.urgent("pass"))
    def test_urgent_release_that_failed(self): self.refuses("list", self.urgent("fail"))
    def test_urgent_release_that_teaches_nothing(self): r = self.r; r.feature(); r.put("process/log.md", LOG + "Frozen 2026-12-31\n"); r.save(); r.record(Kind="release", Arthur="2026-12-31, “Yes”"); self.refuses("fault")
    def test_waited_for_and_taken_back(self):
        r = self.r; r.feature().record(); r.save(); m = r.merge(); r.g("switch", "-qc", "back"); r.g("revert", "-m", "1", "--no-edit", m); r.put("process/records/back.md", "Piece: 9.3\nKind: revert\nReverts: %s\n\n" % m); r.save(); r.merge("back"); self.assertNotIn("9.3", hs.standing_records("origin/main"))
    def test_list_calls_it_a_fix(self): self.r.feature().record(); self.refuses("list", self.r.check(rows=self.row(Kind="fix")))
    def test_other_piece_on_this_branch(self): self.r.feature().record(); self.refuses("list", self.r.check(rows=self.row() + self.row(Item="9.4")))
    def test_two_pieces_on_one_branch(self): self.r.feature().record(Piece="9.3, 9.4"); self.assertEqual([], self.r.check(rows=self.row() + self.row(Item="9.4", Waits_for="9.3")))
    def test_waits_for_something_not_merged(self): self.r.feature().record(); self.refuses("list", self.r.check(rows=self.row(Waits_for="9.1")))
    def test_waited_for_and_shipped_before_the_playbook(self): self.r.feature().record(); self.assertEqual([], self.r.check(rows=self.row(Waits_for="9.1"), gone={"9.1"}))
    def test_flare_has_not_answered(self): self.r.feature().record(); self.refuses("list", self.r.check(rows=self.row(Flare_answers_it_needs="S1-09")))
    def test_flare_has_answered(self): r = self.r; r.put(hs.ANSWERS, '{"S1-09": {"answer": "couldnt-tell"}}'); r.save(); r.main(); r.feature().record(); self.assertEqual([], r.check(rows=self.row(Flare_answers_it_needs="S1-09")))
    def test_answers_nobody_can_read(self):
        for text in ("{", '["S1-09"]', '{"S1-09": "yes"}'):
            r = self.r = Repo(); r.put(hs.ANSWERS, text); r.save(); r.main(); r.feature().record()
            with self.assertRaises(hs.CantCheck): r.check(rows=self.row(Flare_answers_it_needs="S1-09"))
    def after(self, result):
        r = self.r; r.feature(branch="first"); r.record(Piece="9.1"); r.save(); r.g("mv", "process/records/piece.md", "process/records/first.md"); r.save(); m = r.merge("first"); r.feature(text="class A { int two; }\n"); r.put("tests/CTests.cs", "Fact three\n"); r.save(); r.g("reset", "-q", "--hard", "main")
        r.put("tests/CTests.cs", "Fact three\n"); r.cases = r.save(); r.put("src/FlareAI.Flare/C.cs", "c\n"); r.code = r.save(); r.record(); return r.check(rows=self.row(Waits_for="9.1"), passes=[dict(commit=m, kind="merge", results={"lint-menu": result})])
    def test_waited_for_and_passed(self): self.assertEqual([], self.after("pass"))
    def test_waited_for_and_failed_in_flare(self): self.refuses("list", self.after("fail"))
    def test_main_is_frozen(self): r = self.r; r.put("process/log.md", LOG + "Frozen 2026-12-31\n"); r.save(); r.main(); r.feature().record(); self.refuses("list", r.check(rows=self.row()))
    def test_main_is_open_again(self): r = self.r; r.put("process/log.md", LOG + "Frozen 2026-12-30\nOpen again 2026-12-31\n"); r.save(); r.main(); r.feature().record(); self.assertEqual([], r.check(rows=self.row()))
    def allow(self, line="Paid AI allowed 2027-01-10: up to $5"): r = self.r; r.put("process/log.md", LOG + line + "\n"); r.save(); r.main(); return r
    def test_piece_that_needs_paid_ai(self): self.r.feature().record(); self.refuses("list", self.r.check(rows=self.row(Waits_for="Paid AI allowed")))
    def test_paid_ai_was_allowed(self): r = self.allow(); r.feature().record(); self.assertEqual([], r.check(rows=self.row(Waits_for="Paid AI allowed")))
    def test_paid_ai_was_stopped_again(self): r = self.allow("Paid AI allowed 2027-01-10\nNo paid AI 2027-01-12"); r.feature().record(); self.refuses("list", r.check(rows=self.row(Waits_for="Paid AI allowed")))
    def test_job_that_asks_the_live_model(self):
        for text in ("vm.ps1 test -All -Live\n", "$env:ANTHROPIC_API_KEY = $k\n", ".\\Bench.exe trial starters --live --limit 1\n"): self.r = Repo(); self.r.feature(src="scripts/nightly.ps1", text=text).record(); self.refuses("paid")
    def test_job_on_saved_answers(self): self.r.feature(src="scripts/nightly.ps1", text="$env:HOUSESTYLE_TEST_BIFROST_KEY = \"none\"\nvm.ps1 test -All\n# no paid AI, so never -Live\n").record(); self.assertEqual([], self.r.check())
    def test_job_that_asks_the_live_model_once_allowed(self): r = self.allow(); r.feature(src="scripts/nightly.ps1", text="vm.ps1 test -All -Live\n").record(); self.assertEqual([], r.check())
    def test_todays_prompt_changed(self): r = self.r; p = "src/FlareAI.Core/Prompts/action-check.md"; r.put(p, "old\n"); r.save(); r.main(); r.feature(src=p, text="new\n").record(); self.refuses("prompt")
    def test_new_prompt_beside_todays(self): self.r.feature(src="src/FlareAI.Core/Prompts/action-quiz.md", text="new\n").record(); self.assertEqual([], self.r.check())
    def test_paid_ai_allowed_without_his_words(self): r = self.r; r.feature(); r.put("process/log.md", LOG + "Paid AI allowed 2027-01-10\n"); r.record(); self.refuses("arthur")
    def test_paid_ai_allowed_with_his_words(self): r = self.r; r.feature(); r.put("process/log.md", LOG + "Paid AI allowed 2027-01-10\n"); r.record(Arthur="2027-01-10, “Yes, up to $5”"); self.assertEqual([], r.check())
    def test_night_without_paid_ai(self): b = self.r.base; self.r.feature().record(); night = dict(commit=b, kind="night", results={"a": "pass", "ai-x": "no paid AI"}); self.assertEqual(0, hs.bad_nights([night] * 2)); self.assertEqual(2, hs.bad_nights([dict(night, results={"ai-x": "no paid AI"})] * 2)); self.assertEqual([], self.r.check(rows=self.row(), passes=[night] * 2))
    def test_two_bad_nights(self): b = self.r.base; self.r.feature().record(); self.refuses("list", self.r.check(rows=self.row(), passes=[dict(commit=b, kind="night", results={"a": "fail"})] * 2))
    def test_one_bad_night(self): b = self.r.base; self.r.feature().record(); self.assertEqual([], self.r.check(rows=self.row(), passes=[dict(commit=b, kind="night", results={"a": "fail"})]))
    def merge(self, branch="piece", tool=None, flare=True):
        r = self.r; shutil.copy(os.path.join(HERE, "hs.py"), "process/hs.py"); r.save(); up = tempfile.mkdtemp(); subprocess.run(["git", "init", "-q", "--bare", up], check=True); r.g("remote", "add", "origin", up); r.g("push", "-q", "origin", "main"); r.main()
        r.feature().record(); r.save(); r.g("push", "-q", "origin", "piece"); r.g("switch", "-q", "main"); d = tempfile.mkdtemp()
        with open(d + "/list.csv", "w", encoding="utf-8", newline="") as fh: w = hs.csv.DictWriter(fh, COLS); w.writeheader(); w.writerow(dict(dict.fromkeys(COLS, ""), Item="9.3", Step="1", Branch="piece", Kind="feature", **{"Approved by (his message)": "cmsg_1", "Needs a live run": "yes", "Security": "none"}))
        open(d + "/flare.jsonl", "w").close()
        if tool: r.put("process/hs.py", tool)
        rest = ["merge", branch, "--list", d + "/list.csv"] + (["--flare", d + "/flare.jsonl"] if flare else []); self.last = rest; out = io.StringIO(); hs.TREES.clear(); hs.ADDED.clear()
        if not tool and flare:
            with contextlib.redirect_stdout(out): return hs.main(rest), out.getvalue()
        x = subprocess.run([sys.executable, "process/hs.py" if tool else os.path.join(HERE, "hs.py")] + rest, capture_output=True, text=True); return x.returncode, x.stdout
    def test_merge_when_main_changed_the_same_file(self):
        r = self.r; self.merge(); r.put("src/FlareAI.Flare/A.cs", "other\n"); r.save(); r.g("push", "-q", "origin", "main"); code, out = self.again(); self.assertEqual(1, code, out); self.assertIn("same", out.replace("this changes too", "same"))
    def test_merge_when_only_the_log_conflicts(self):
        r = self.r; self.merge(); r.g("switch", "-q", "piece"); r.put("process/log.md", LOG + "mine\n"); r.save(); r.g("push", "-q", "origin", "piece"); r.g("switch", "-q", "main"); r.put("process/log.md", LOG + "theirs\n"); r.save(); r.g("push", "-q", "origin", "main"); code, out = self.again(); self.assertEqual(1, code, out); self.assertIn("conflicts", out)
    def again(self):
        hs.TREES.clear(); hs.ADDED.clear(); out = io.StringIO()
        with contextlib.redirect_stdout(out): return hs.main(self.last), out.getvalue()
    def test_every_answer_is_kept(self):
        self.merge(); self.r.put("src/FlareAI.Flare/A.cs", "other\n"); self.r.save(); self.r.g("push", "-q", "origin", "main"); self.again()
        with open(os.path.join(os.path.dirname(self.last[3]), "events.jsonl"), encoding="utf-8") as fh: got = [hs.json.loads(l) for l in fh]
        self.assertEqual([("merge passed", ["9.3"], []), ("merge refused", ["9.3"], ["list"])], [(x["what"], x["pieces"], x["rules"]) for x in got]); self.assertEqual({self.r.g("rev-parse", "origin/piece")}, hs.let_in(self.last[3]))
    def test_merge_command(self): code, out = self.merge(); self.assertEqual(0, code, out); self.assertIn("at exactly " + self.r.g("rev-parse", "origin/piece"), out)
    def test_merge_a_branch_not_on_the_list(self): self.r.g("branch", "other"); code, out = self.merge("main"); self.assertEqual(1, code, out)
    def test_merge_without_flare_results(self): self.assertEqual(2, self.merge(flare=False)[0])
    def test_merge_with_an_old_copy_of_the_tool(self):
        with open(os.path.join(HERE, "hs.py"), encoding="utf-8") as fh: code, out = self.merge(tool=fh.read() + "# older\n")
        self.assertEqual(2, code, out)
    def test_cannot_check_is_not_a_pass(self):
        self.r.g("rm", "-q", "process/playbook.md"); self.r.save(); self.r.main(); self.r.feature().record()
        with self.assertRaises(hs.CantCheck): self.r.check()
        self.assertEqual(2, subprocess.run([sys.executable, os.path.join(HERE, "hs.py"), "check"], capture_output=True).returncode)

COLS = ["Order", "Item", "Title", "Step", "Branch", "Waits for", "Files it will likely change", "New files", "Approved by (his message)", "Security", "Needs a live run", "Risk", "What it gives", "Tests", "Kind", "Who has it", "Flare answers it needs", "Done (only what GitHub can’t show)"]
PLAN = "# 01\n\n## 1.1 First\nReady: yes\nWrites: closed files\nUnproven: nothing\nHostile reader: found 4, 0 left\nCases: ten\nMost likely fault: a lost link\n\n## 1.2 Second\nReady: yes\nWrites: nothing\nUnproven: does Flare reopen it\nHostile reader: not needed\nCases: ten\nMost likely fault: none\n"
class List(unittest.TestCase):
    def rows(self, *rs): return {r[0]: dict(dict.fromkeys(COLS, ""), Item=r[0], **{"Waits for": r[1], "Files it will likely change": r[2], "Branch": "b" + r[0], "Approved by (his message)": "cmsg_1"}) for r in rs}
    def test_picks_side_by_side_and_not_the_same_file(self):
        p, w = hs.choose(self.rows(("1.1", "", "a.cs"), ("1.2", "1.1", "b.cs"), ("1.3", "", "a.cs; c.cs"), ("1.4", "", "d.cs")), {}, set(), {}, [], lambda i: [], 3)
        self.assertEqual([["1.1"], ["1.4"]], p); self.assertIn("waits for 1.1", w["1.2"]); self.assertIn("same file", w["1.3"])
    def test_waits_until_flare_passed(self): self.assertIn("pass in Flare", hs.choose(self.rows(("1.1", "", ""), ("1.2", "1.1", "")), {"1.1": "r"}, set(), {}, [], lambda i: [], 3)[1]["1.2"])
    def test_pieces_on_one_branch_go_together(self): r = self.rows(("1.1", "", "a.cs"), ("1.2", "1.1", "a.cs")); r["1.2"]["Branch"] = "b1.1"; self.assertEqual([["1.1", "1.2"]], hs.choose(r, {}, set(), {}, [], lambda i: [], 3)[0]); self.assertEqual(1, len(hs.order(r)["chain"]))
    def test_only_fixes_after_two_bad_nights(self): self.assertEqual([], hs.choose(self.rows(("1.1", "", "a.cs")), {}, set(), {}, [], lambda i: [], 3, True)[0])
    def test_not_approved_does_not_start(self): r = self.rows(("1.1", "", "a.cs")); r["1.1"]["Approved by (his message)"] = ""; self.assertEqual([], hs.choose(r, {}, set(), {}, [], lambda i: [], 3)[0])
    def test_plan_not_ready_does_not_start(self): self.assertEqual([], hs.choose(self.rows(("1.1", "", "a.cs")), {}, set(), {}, [], lambda i: [hs.R("plan", "no")], 3)[0])
    def test_file_of_open_work(self): self.assertEqual([], hs.choose(self.rows(("1.1", "", "a.cs")), {}, set(), {}, ["a.cs"], lambda i: [], 3)[0])
    def test_same_answer_each_time(self): r = self.rows(*[("1.%d" % i, "", "f%d.cs" % (i % 4)) for i in range(1, 9)]); self.assertEqual(hs.choose(r, {}, set(), {}, [], lambda i: [], 3), hs.choose(r, {}, set(), {}, [], lambda i: [], 3))
    def test_piece_that_waits_for_an_answer(self): r = self.rows(("1.1", "", "a.cs")); self.assertEqual([], hs.ready_in(self.folder(), r)("1.1")); r["1.1"]["Flare answers it needs"] = "S1-09, S3-14"; self.assertIn("S1-09, S3-14", hs.ready_in(self.folder(), r)("1.1")[0].text)
    def test_piece_that_waits_for_paid_ai(self): r = self.rows(("1.1", "Paid AI allowed", "a.cs")); self.assertEqual("paid", hs.ready_in(self.folder(), r)("1.1")[0].rule); self.assertTrue(hs.brief("1.1", r, self.folder())[0]); self.assertEqual([], hs.problems(r))
    def test_only_pieces_with_a_step_are_on_the_list(self):
        p = tempfile.mkdtemp() + "/l.csv"
        with open(p, "w", encoding="utf-8", newline="") as fh: w = hs.csv.DictWriter(fh, COLS); w.writeheader(); [w.writerow(dict(dict.fromkeys(COLS, ""), Item=i, Step=s)) for i, s in (("1.1", "3"), ("1.2", "Not in 1.0.0: x"), ("1.3", "Dropped: y"), ("1.4", ""))]
        self.assertEqual(["1.1"], list(hs.read_list(p)))
    def test_circle(self): self.assertTrue(any("circle" in x.text for x in hs.problems(self.rows(("1.1", "1.2", ""), ("1.2", "1.1", "")))))
    def test_waits_for_nothing_on_the_list(self): self.assertTrue(hs.problems(self.rows(("1.1", "9.9", ""))))
    def test_longest_chain(self): self.assertEqual(["1.1", "1.2", "1.3"], hs.order(self.rows(("1.1", "", "a"), ("1.2", "1.1", "b"), ("1.3", "1.2", "c"), ("1.4", "", "d")))["chain"])
    def test_plan_ready(self): self.assertEqual([], hs.plan_ready(PLAN, "1.1"))
    def test_plan_with_an_open_flare_question(self): self.assertIn("Flare hasn’t been asked", hs.plan_ready(PLAN, "1.2")[0].text)
    def test_hostile_reader_who_found_nothing_says_what_they_tried(self): self.assertTrue(hs.plan_ready(PLAN.replace("found 4, 0 left", "found 0, 0 left"), "1.1")); self.assertEqual([], hs.plan_ready(PLAN.replace("found 4, 0 left", "found 0, 0 left, tried six odd topics"), "1.1"))
    def test_plan_writes_files_without_a_hostile_reader(self): self.assertTrue(hs.plan_ready(PLAN.replace("found 4, 0 left", "not needed"), "1.1"))
    def test_shared_part_without_a_guard(self): self.assertTrue(hs.plan_ready(PLAN, "1.1", True)); self.assertEqual([], hs.plan_ready(PLAN.replace("Ready: yes\nWrites: closed", "Guard: none, one caller\nReady: yes\nWrites: closed"), "1.1", True))
    def test_plan_builds_two_and_the_list_splits_them(self):
        r = self.rows(("1.1", "", "a.cs"), ("1.3", "", "b.cs")); d = self.folder(PLAN.replace("## 1.1 First", "## 1.1 and 1.3 First")); self.assertTrue(hs.ready_in(d, r)("1.1")); r["1.3"]["Branch"] = "b1.1"; self.assertEqual([], hs.ready_in(d, r)("1.1"))
    def test_plan_heading_that_only_mentions_it(self): self.assertIn("a lost link", hs.section("## 1.4 Other (after 1.1)\nx\n\n" + PLAN, "1.1"))
    def test_small_fix_with_an_open_flare_question(self): r = self.rows(("1.2", "", "a.cs")); r["1.2"].update(Kind="fix", Risk="low"); self.assertTrue(hs.ready_in(self.folder(), r)("1.2"))
    def test_folder_and_a_file_in_it(self): self.assertEqual([["1.1"]], hs.choose(self.rows(("1.1", "", "src/A/"), ("1.2", "", "src/A/b.cs")), {}, set(), {}, [], lambda i: [], 3)[0])
    def test_new_fix_goes_first(self): r = self.rows(("1.1", "", "a.cs"), ("1.2", "", "b.cs")); r["1.1"]["Order"] = "1"; r["1.2"]["Kind"] = "fix"; self.assertEqual([["1.2"], ["1.1"]], hs.choose(r, {}, set(), {}, [], lambda i: [], 3)[0])
    def test_plan_form_half_empty(self): self.assertTrue(hs.plan_ready(PLAN.replace("Cases: ten\nMost likely fault: a lost link\n", ""), "1.1"))
    def folder(self, text=PLAN):
        d = tempfile.mkdtemp()
        with open(d + "/01-x.md", "w", encoding="utf-8") as fh: fh.write(text)
        return d
    def test_no_plan_for_a_feature(self): r = self.rows(("7.7", "", "a.cs")); ready = hs.ready_in(self.folder(), r); self.assertTrue(ready("7.7")); r["7.7"].update(Kind="fix", Risk="low"); self.assertEqual([], ready("7.7"))
    def test_plan_that_names_no_piece(self): self.assertEqual(1, hs.main(["plan", self.folder("# Nothing here\n") + "/01-x.md"]))
    NESTED = PLAN + "\n## 1.4 Whole\nThe design of it.\n\n### 1.5 The first part\nReady: yes\nWrites: nothing\nUnproven: nothing\nHostile reader: not needed\nCases: two\nMost likely fault: none known\n"
    def test_a_part_s_form_is_not_the_whole_piece_s(self): self.assertTrue(hs.plan_ready(self.NESTED, "1.4")); self.assertEqual([], hs.plan_ready(self.NESTED, "1.5"))
    def test_brief_of_a_part_holds_the_whole_design(self): r = self.rows(("1.5", "", "a.cs"), ("1.4", "1.5", "a.cs")); r["1.5"]["Part of"] = "1.4"; no, t = hs.brief("1.5", r, self.folder(self.NESTED)); self.assertEqual([], no); self.assertIn("The design of it", t)
    def test_small_fix_whose_plan_has_no_heading_for_it(self): r = self.rows(("7.7", "", "a.cs")); r["7.7"].update(Kind="fix", Risk="low", Plan="13"); self.assertIn("no heading", hs.ready_in(self.folder(), r)("7.7")[0].text)
    def test_brief_only_when_what_it_waits_for_is_merged(self):
        Repo(); d2 = tempfile.mkdtemp(); d1 = self.folder()
        with open(d1 + "/01-x.md", encoding="utf-8") as fh: one = fh.read()
        with open(d1 + "/02-y.md", "w", encoding="utf-8") as fh: fh.write(one.replace("## 1.1 First", "## 1.6 Later").split("## 1.2")[0])
        def go(done, *more):
            with open(d2 + "/l.csv", "w", encoding="utf-8", newline="") as fh:
                w = hs.csv.DictWriter(fh, COLS); w.writeheader()
                for i, wait in (("1.1", ""), ("1.6", "1.1")): w.writerow(dict(dict.fromkeys(COLS, ""), Item=i, Step="1", Branch="b" + i, **{"Waits for": wait, "Approved by (his message)": "cmsg_1", "Done (only what GitHub can’t show)": done if i == "1.1" else ""}))
            out = io.StringIO()
            with contextlib.redirect_stdout(out): return hs.main(["brief", "1.6", "--list", d2 + "/l.csv", "--plans", d1, *more]), out.getvalue()
        code, out = go(""); self.assertEqual(1, code, out); self.assertIn("1.6 waits for 1.1, which isn’t merged", out)
        log = d2 + "/events.jsonl"; self.assertFalse(os.path.exists(log)); self.assertEqual(0, go("0.3.26", "--look")[0]); self.assertFalse(os.path.exists(log)); self.assertEqual(0, go("0.3.26")[0]); self.assertTrue(os.path.exists(log))
    def test_brief_without_a_branch(self): r = self.rows(("1.1", "", "a.cs")); r["1.1"]["Branch"] = ""; self.assertTrue(hs.brief("1.1", r, self.folder())[0])
    def test_plan_says_no(self): self.assertTrue(hs.plan_ready(PLAN.replace("Ready: yes", "Ready: no, a choice is open"), "1.1"))
    def test_plan_misses_the_piece(self): self.assertTrue(hs.plan_ready(PLAN, "1.3")); self.assertTrue(hs.plan_ready(PLAN, "11.1"))
    def test_brief(self):
        d = self.folder(); r = self.rows(("1.1", "", "a.cs"))
        no, t = hs.brief("1.1", r, d); self.assertEqual([], no); self.assertIn("say its name in your first report", t); self.assertIn("a lost link", t); self.assertNotIn("Second", t)
        r["1.1"]["Approved by (his message)"] = ""; self.assertTrue(hs.brief("1.1", r, d)[0])

class Watch(unittest.TestCase):
    def setUp(self): self.r = Repo(); self.now = dt.datetime.now(dt.timezone.utc)
    def kinds(self, passes=(), github=None, rows=None): hs.TREES.clear(); hs.ADDED.clear(); w = hs.watch("origin/main", self.r.base, github, passes, self.now, rows=rows); return {k for k, _ in w["act"]}, w
    def test_all_followed(self): self.r.feature().record(); self.r.save(); m = self.r.merge(); k, w = self.kinds([dict(commit=m, kind="merge", results={"lint-menu": "pass"})]); self.assertEqual(set(), k); self.assertIn("All 1", w["words"])
    def test_merged_without_a_record(self): self.r.feature(); self.r.merge(); self.assertIn("skipped", self.kinds()[0])
    def test_pushed_straight_to_main(self): self.r.put("src/FlareAI.Flare/A.cs", "x\n"); self.r.save(); self.r.g("update-ref", "refs/remotes/origin/main", "HEAD"); self.assertIn("skipped", self.kinds()[0])
    def test_step_overridden(self): self.r.feature(src="src/FlareAI.Core/Style/T.cs").record(Skipped="compared, a comment"); self.r.save(); self.r.merge(); self.assertIn("overridden", self.kinds()[0])
    def test_not_tried_in_flare(self): self.r.feature().record(); self.r.save(); m = self.r.merge(); self.assertIn("untried", self.kinds([dict(commit=m, kind="merge", results={"old": "pass"})])[0]); self.assertIn("flare", self.kinds([dict(commit=m, kind="merge", results={"lint-menu": "fail"})])[0])
    def test_flare_ran_on_an_older_build(self): self.r.feature().record(); self.r.save(); self.r.merge(); self.assertIn("untried", self.kinds([dict(commit=self.r.base, kind="merge", results={"lint-menu": "pass"})])[0])
    def test_quiet_branch(self):
        self.r.feature().record(); self.r.save("late", at=(self.now - dt.timedelta(hours=9)).strftime("%Y-%m-%dT%H:%M:%SZ")); self.r.g("update-ref", "refs/remotes/origin/piece", "HEAD"); self.assertIn("stuck", self.kinds()[0])
    def test_branch_on_an_old_playbook(self): r = self.r; r.feature().record(); r.save(); r.g("update-ref", "refs/remotes/origin/piece", "HEAD"); r.g("switch", "-q", "main"); r.put("process/playbook.md", BOOK.replace("3", "4")); r.save(); r.main(); self.assertIn("old copy", self.kinds()[0])
    def test_night_failed(self): self.assertIn("flare", self.kinds([dict(commit=self.r.base, kind="night", results={"walk-rule": "fail"})])[0])
    def test_what_it_could_not_read_is_said(self): self.assertEqual(["Flare results", "GitHub’s runs"], self.kinds(None)[1]["unread"])
    def test_rerun_is_seen(self): self.assertIn("rerun", self.kinds(github=lambda p: {"workflow_runs": [dict(name="build", conclusion="success", head_branch="x", run_attempt=2)]})[0])
    def test_builder_who_never_pushed(self): self.assertIn("stuck", self.kinds(rows={"9.3": {"Branch": "piece", "Who has it": "a task"}})[0])
    def test_merge_judged_by_the_rules_of_its_day(self):
        self.r.feature(); self.r.merge(); tip = self.r.g("rev-parse", "piece"); hs.TREES.clear(); hs.ADDED.clear(); self.assertNotIn("skipped", {k for k, _ in hs.watch("origin/main", self.r.base, None, [], self.now, judged={tip})["act"]}); self.assertIn("skipped", self.kinds()[0])
    def test_frozen_is_said(self): self.r.put("process/log.md", LOG + "Frozen 2026-12-31\n"); self.r.save(); self.r.main(); self.assertIn("frozen", self.kinds()[0])
    def test_failure_from_before_the_last_look_back(self):
        self.r.feature().record(); self.r.save(); m = self.r.merge(); hs.TREES.clear(); hs.ADDED.clear(); self.assertIn("flare", {k for k, _ in hs.watch("origin/main", m, None, [dict(commit=m, kind="merge", results={"lint-menu": "fail"})], self.now)["act"]})
    def test_other_test_failed_in_the_newest_run(self): self.assertIn("flare", self.kinds([dict(commit=self.r.base, kind="merge", results={"toast": "fail"})])[0])
    def test_night_that_ran_one_test(self): self.assertIn("untried", self.kinds([dict(commit=self.r.base, kind="night", results={"old": "pass"})])[0])
    def test_waited_for_and_never_tried_for_want_of_ai(self): self.r.feature(); self.r.put("tests/e2e/tests/ai-x.ps1", "x\n"); self.r.code = self.r.save(); self.r.record(Flare="ai-x"); self.r.save(); m = self.r.merge(); self.assertIn("untried", self.kinds([dict(commit=m, kind="merge", results={"ai-x": "no paid AI"})])[0])
    def test_only_an_ai_test_may_want_ai(self):
        p = "/tmp/y-%d.jsonl" % os.getpid()
        for t, fine in (("ai-x", True), ("lint-menu", False)):
            self.r.put(p, '{"commit": "HEAD", "kind": "night", "results": {"%s": "no paid AI"}}\n' % t)
            if fine: self.assertEqual(1, len(hs.flare_passes(p)))
            else: self.assertRaises(hs.CantCheck, hs.flare_passes, p)
    def test_release_since_the_last_look_back(self): self.r.feature().record(); self.r.save(); self.r.merge(); self.r.g("tag", "v1.0.0"); self.assertIn("look back", self.kinds()[0])
    def test_main_is_red(self): self.assertIn("main", self.kinds(github=lambda p: {"workflow_runs": [dict(name="build", conclusion="failure", head_branch="main", run_attempt=1)]})[0])
    def test_passed_the_second_time(self): self.r.feature().record(); self.r.save(); m = self.r.merge(); k = self.kinds([dict(commit=m, kind="merge", results={"lint-menu": "fail"}), dict(commit=m, kind="again", results={"lint-menu": "pass"})])[0]; self.assertIn("rerun", k); self.assertIn("flare", k); self.assertIn("flare", self.kinds([dict(commit=m, kind="merge", results={"lint-menu": v}) for v in ("fail", "pass")])[0])
    def test_quiet_branch_with_no_record(self):
        self.r.feature(); self.r.save("late", at=(self.now - dt.timedelta(hours=9)).strftime("%Y-%m-%dT%H:%M:%SZ")); self.r.g("update-ref", "refs/remotes/origin/piece", "HEAD"); self.assertIn("stuck", self.kinds(rows={"9.3": {"Branch": "piece", "Who has it": ""}})[0]); self.assertEqual(set(), self.kinds()[0])
    def test_code_slipped_into_the_merge(self): r = self.r; r.feature().record(); r.save(); r.merge(); r.put("src/FlareAI.Flare/A.cs", "sneaky\n"); r.g("add", "-A"); r.g("commit", "-q", "--amend", "--no-edit"); r.main(); self.assertTrue(any("inside the merge" in t for _, t in self.kinds()[1]["act"]))
    def test_time_to_look_back(self):
        old, hs.LOOK_BACK = hs.LOOK_BACK, 1
        try: self.r.feature().record(); self.r.save(); self.r.merge(); self.assertIn("look back", self.kinds()[0])
        finally: hs.LOOK_BACK = old
    def test_flare_result_nobody_can_read(self):
        self.r.put("/tmp/x-%d.jsonl" % os.getpid(), '{"commit": "HEAD", "passed": true}\n')
        with self.assertRaises(hs.CantCheck): hs.flare_passes("/tmp/x-%d.jsonl" % os.getpid())
    def test_numbers(self): self.r.feature().record(); self.r.save(); self.r.merge(); n = hs.numbers("origin/main", self.r.base); self.assertEqual(1, n["changes with a record"]); self.assertEqual({"look 1": 0}, n["serious findings"])

def one(name):
    FIRED.clear()
    with open(os.devnull, "w") as out, contextlib.redirect_stdout(out): r = unittest.TextTestRunner(stream=out, verbosity=0).run(unittest.defaultTestLoader.loadTestsFromName(name, sys.modules[__name__]))
    return name, r.testsRun, [t for _, t in r.failures + r.errors], {l for rule, l in FIRED if {x for y, x in FIRED if y == rule} == {l}}
if __name__ == "__main__":                                                       # side by side, one process for each core
    names = ["%s.%s" % (c.__name__, n) for c in (Check, List, Watch) for n in unittest.defaultTestLoader.getTestCaseNames(c)]
    with cf.ProcessPoolExecutor() as pool: done = list(pool.map(one, names))
    bad = [(n, t) for n, ran, f, _ in done for t in (f or ([] if ran == 1 else ["it didn’t run"]))]
    bare = places() - set().union(*(p for *_, p in done))
    bad += [("hs.py line %d" % l, "no case shows that this refusal works on its own") for l in sorted(bare)]
    for n, t in bad: print("FAILED %s\n%s" % (n, t))
    print("%d cases for %d refusals, %d failed" % (len(done), len(places()), len(bad))); sys.exit(1 if bad or len(done) != len(names) else 0)
