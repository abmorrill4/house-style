#!/usr/bin/env python3
"""Good and bad cases for measure.py, on made-up changes and a small repository. No network. Run: python3 process/test_measure.py"""
import csv, json, os, subprocess, sys, tempfile, unittest
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import measure as m

COLS = "number commit merged_at kind product_lines files commits first_to_merge_h first_to_last_commit_h last_commit_to_merge_h merge_to_release_h release full_runs runs_repeated_on_a_commit failed_then_passed merge_reran_same_files review_written review_mentioned live_run_named plan_named record looks looked_by refused title".split()
def made(changes, faults, final=True, days=7):
    d = tempfile.mkdtemp()
    for name, cols, rs in (("changes.csv", COLS, changes), ("faults.csv", ["number", "found_by"], faults)):
        with open(os.path.join(d, name), "w", newline="") as fh: w = csv.DictWriter(fh, cols); w.writeheader(); w.writerows(rs)
    with open(os.path.join(d, "range.json"), "w") as fh: json.dump(dict(from_commit="a", to_commit="b", start="s", end="e", faults_close="c", faults_final=final, fault_days=days), fh)
    return d
def ch(n, h=2.0, lines=50, **k): return [dict(dict.fromkeys(COLS, 0), number=i, kind="fix", product_lines=lines, first_to_merge_h=h + i % 5 / 10, merge_to_release_h=10, merge_reran_same_files=1, **k) for i in range(n)]
def fl(n, by="writer"): return [dict(number=i, found_by=by) for i in range(n)]
verdict = lambda out, name: next(q for n, _, q in out if n == name)

class Sum(unittest.TestCase):
    def test_counts(self):
        s = m.summary(made(ch(9) + ch(1, lines=0), fl(3) + fl(2, "look") + fl(1, "unclear"))); q = s["quality"]
        self.assertEqual((10, 9, 6, 3, 2, 1), (s["changes"], s["product_changes"], q["faults_after_merging"], q["met_by_a_person_or_flare"], q["found_by_looking"], q["finder_unclear"]))
    def test_a_rate_carries_its_base_and_interval(self): r = m.rate(5, 10); self.assertEqual((5, 10, 50), (r["count"], r["of"], r["percent"])); self.assertTrue(r["low"] < 30 < 70 < r["high"])
    def test_nothing_to_measure(self): self.assertIsNone(m.summary(made(ch(2, lines=0), []))["quality"]["per_10_product_changes"])
class Compare(unittest.TestCase):
    def test_a_big_drop_is_real(self): self.assertLess(verdict(m.compare(made(ch(60), fl(60)), made(ch(60), fl(15))), "faults after merging"), 0.05)
    def test_a_small_drop_is_not(self): self.assertGreater(verdict(m.compare(made(ch(10), fl(9)), made(ch(10), fl(5))), "faults after merging"), 0.05)
    def test_no_verdict_on_faults_too_early(self): out = m.compare(made(ch(60), fl(60)), made(ch(60), fl(1), final=False)); self.assertNotIn("faults after merging", [n for n, *_ in out]); self.assertIn("too early", out[0][1])
    def test_different_days_are_refused(self):
        with self.assertRaises(m.CantRead): m.compare(made(ch(9), []), made(ch(9), [], days=14))
    def test_nothing_to_compare(self): self.assertIsNone(m.compare(made(ch(9), []), made(ch(9, lines=0), []))[0][2])
    def test_faster_with_the_same_sizes(self): self.assertLess(verdict(m.compare(made(ch(20, 9.0), []), made(ch(20, 1.0), [])), "first commit to merge"), 0.05)
    def test_only_smaller_changes_is_not_faster(self): self.assertIsNone(verdict(m.compare(made(ch(20, 9.0, 5000), []), made(ch(20, 1.0, 10), [])), "first commit to merge"))
    def test_same_answer_each_time(self): a, b = made(ch(20, 3.0) + ch(9, 5.0, 500), fl(9)), made(ch(20, 2.9) + ch(9, 4.0, 500), fl(8)); self.assertEqual(m.compare(a, b), m.compare(a, b))
class Rows(unittest.TestCase):
    def setUp(self):
        os.chdir(tempfile.mkdtemp()); g = self.g; g("init", "-q", "-b", "main"); g("config", "user.email", "t@example.com"); g("config", "user.name", "t"); os.environ["GIT_COMMITTER_DATE"] = "2026-01-01T00:00:00Z"; g("commit", "-q", "--allow-empty", "-m", "start"); del os.environ["GIT_COMMITTER_DATE"]; self.a = g("rev-parse", "HEAD")
        g("switch", "-qc", "p"); os.makedirs("process/records")
        with open("process/records/p.md", "w") as fh: fh.write("Piece: 1.1\nLook: abcdef1, serious 0, other 0\n\n## Look 1\nBy: a new agent, model-x\n")
        g("add", "-A"); g("commit", "-q", "-m", "work"); self.files = []; self.said = "Review of %s: clean"; self.tip = g("rev-parse", "HEAD"); g("switch", "-q", "main"); g("merge", "-q", "--no-ff", "-m", "Merge pull request #7 from x/p", "p"); self.b = g("rev-parse", "HEAD"); self.real, m.gh = m.gh, self.gh; self.bugs = []
    def tearDown(self): m.gh = self.real
    def g(self, *a): return subprocess.run(["git", *a], capture_output=True, text=True, check=True).stdout.strip()
    def gh(self, path):
        at = self.g("log", "-1", "--format=%cI", self.tip); run = dict(head_sha=self.tip, created_at=at, run_attempt=1)
        if path.startswith("pulls/7/commits"): return [dict(sha=self.tip, parents=[1], commit=dict(author=dict(date=at)))]
        if path.startswith("pulls/7/reviews"): return []
        if path.startswith("pulls/7/files"): return [dict(filename="src/A.cs", additions=5, deletions=1, status="modified")] + self.files
        if path.startswith("pulls/7"): return dict(user=dict(login="x"), head=dict(ref="p", sha=self.tip), body="Reviewed. Ran the live tests", merged_at=at, title="Fix a thing")
        if path.startswith("actions"): return dict(workflow_runs=[dict(run, conclusion="failure"), dict(run, conclusion="success")])
        if path.startswith("issues/7/comments"): return [dict(body=self.said % self.tip[:8])]
        if "/check-runs?" in path: return dict(check_runs=[dict(id=5, conclusion="failure", completed_at=at)])
        if path.startswith("check-runs/5"): return [dict(title="Refused look", message="nobody"), dict(title=None, message="other")]
        if path.startswith("issues?"): return self.bugs
        return []
    def rows(self, events=None): return m.rows(self.a, self.b, None, 7, tempfile.mkdtemp(), events)
    def reviewed(self): return self.rows()["discipline"]["written_review_naming_a_commit"]["count"]
    def test_a_review_in_a_comment_counts(self): self.assertEqual(1, self.reviewed())
    def test_a_review_that_names_no_commit_does_not(self): self.said = "Looks good %s"; self.assertEqual(0, self.reviewed())
    def test_a_look_in_the_record_counts_the_same(self): self.said = "Looks good %s"; self.files = [dict(filename="process/records/p.md", additions=1, deletions=0, status="added")]; self.assertEqual(1, self.reviewed())
    def test_what_github_turned_away_and_who_looked(self): self.files = [dict(filename="process/records/p.md", additions=1, deletions=0, status="added")]; s = self.rows(); self.assertEqual({"look": 1}, s["turned_away"]["on_github"]); self.assertEqual({"a new agent, model-x": 1}, s["looked_by"])
    def test_dropped_work_and_merge_refusals(self):
        at = self.g("log", "-1", "--format=%cI", self.b); p = os.path.join(tempfile.mkdtemp(), "events.jsonl"); line = lambda what, rules=(), text="": json.dumps(dict(at=at, what=what, pieces=["1.1"], rules=list(rules), text=text)) + "\n"
        with open(p, "w") as fh: fh.write(line("handed out") + line("handed out") + line("stopped", text="went quiet") + line("merge refused", ["look", "list"]))
        s = self.rows(p)
        self.assertEqual((1, 1, 1, ["went quiet"]), tuple(s["dropped"][k] for k in ("handed_out", "started_again", "stopped", "why"))); self.assertEqual({"look": 1, "list": 1}, s["turned_away"]["at_merge"])
    def test_one_change(self):
        s = self.rows(); self.assertEqual((1, 1, 1, 1), (s["product_changes"], s["waste"]["repeated_on_the_same_commit"], s["waste"]["failed_then_passed_unchanged"], s["discipline"]["written_review_naming_a_commit"]["count"]))
    def test_a_fault_in_our_own_tools_is_left_out(self):
        at = m.when(self.g("log", "-1", "--format=%cI", self.b)) + m.dt.timedelta(hours=1); bug = lambda n, body: dict(number=n, created_at=at.isoformat(), body=body, title="t", labels=[])
        self.bugs = [bug(1, "Found by: Flare\nIn: product"), bug(2, "Found by: look\nIn: test")]; self.assertEqual({"Flare": 1}, self.rows()["quality"]["found_by"])
    def test_github_not_answering_gives_no_result(self):
        def no(path): raise m.CantRead("no")
        m.gh = no
        with self.assertRaises(m.CantRead): self.rows()
    def test_a_crash_is_not_a_result(self): self.assertEqual(2, subprocess.run([sys.executable, os.path.join(HERE, "measure.py"), "sum", "/nowhere"], capture_output=True).returncode)
if __name__ == "__main__": unittest.main(warnings="ignore")
