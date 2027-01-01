---
name: fix-a-fault
description: Use when something is wrong in merged House Style code, whoever found it (a writer's report, a failed Flare or nightly run, a look, another task), and when a test passes only on its second run. Says how to sort it, prove it, fix it and change the check that missed it.
---
# Fix a fault, and learn from it
Read `process/playbook.md` first.

1. **Is it known?** Search the open and closed issues, the records and the list. If so, link it and stop.
2. **Is it a security weakness?** Then rule 9 of the playbook, and nothing in public.
3. **File it** in our own words, never the writer's, with two lines `measure.py` reads:
   `Found by: writer | Arthur | Flare | look | ordinary tests | other work` and `In: product | test | tool`.
4. **Is it urgent?** Lost or damaged text, House Style or Flare not working, or security, in the version writers have. Then ask Arthur once:
   may this go out as an urgent release when it's fixed? Start the fix without waiting. Anything else goes on the list.
5. **Show it** with the smallest test that fails on `main`. If it comes and goes, run it in a loop until it fails, and keep what made it fail.
   If nothing does, make the test record more the next time it fails, say on the issue what was tried, and leave it open. It holds nobody up.
6. **Find the cause,** and look for the same cause in the rest of the code. Find the change that brought it (`git log -S`, `git bisect`).
7. **Fix it** with `build-a-piece`, as a small fix.
8. **Fill in the record's `Fault:` line:** the cause, who found it (the issue says), the check that should have caught it, what brought it, and what
   changed. Pick the first that works: design, type, build check, test, words. Show the new check failing on this fault. "nothing: …" with the reason is a fair answer the
   first time a cause appears. The second time the tool refuses it, and refuses words unless they say why nothing stronger works.
9. **When a second fix for the same fault fails,** write down the belief both were built on, and test that before a third.

If a writer reported it, draft an answer for Arthur once the fix is out.

## A report from a tester
Look first with `pwsh scripts/related.ps1 -Report N` in the private `house-style-factory` repo. It lists the reports, issues and merged
pull requests about the same rule or topic. Then say which it is:
- **Fixed.** Name the pull request and the release.
- **Already tracked.** Name the issue and add a `Source report` line to it.
- **Decided before.** Name the earlier report and why. A one-off closed earlier comes back here if more reports arrive.
- **New.** Only a report that is none of these becomes an issue.

The issue starts with `Source report: house-style-reports#N`, one line per report, and never holds the report's text or a tester's name.
After a release, `release.ps1` lists the open `problem` and `false-positive` reports whose issues are all closed. Close those, and close
by hand the ones it never lists: crash reports (`error`) and reports that no issue names.
