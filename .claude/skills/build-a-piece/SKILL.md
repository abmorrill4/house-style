---
name: build-a-piece
description: Use when you build a House Style piece or fix, from the brief to a finished pull request. Says what comes first, what you run, whom you start to write cases and to look, and what the record needs.
---
# Build a piece
Read `process/playbook.md` first. The brief has the piece, its plan and its branch name. The plan wins over
the list. When the plan and the code disagree on a detail, go on and note it in your report. Stop only when it changes the design.

1. **Branch** from the newest `main`, with the name in the brief. If your session may push only to a branch of its own, use that
   one and say its name in your first report, because the list has to say it before anything can merge.
2. **Cases first.** For anything bigger than a small fix, start a new agent. Give it the plan's section and nothing about how you mean to
   build it. It writes what must work, what must not change, and correct text that looks like the error. For a small fix, write them yourself.
   New code gets a stub that throws `NotImplementedException`, so the cases compile. Prefer a row in a shared set to a new test.
3. **Commit them alone,** `git push -u origin <branch>`, open a draft pull request, and let the run finish before you push again, because a new push
   stops it. At least one new case has to fail, and all have to compile. That commit goes after `Cases:` in the record, which you start now.
   `test`, `build` and `process` fail on this commit, and `package` too while a stub in `src/` has no `changes/` note. Nothing else should. Commit the record now, and push it with your first building step.
   A piece that uses AI gets made-up answers, as `docs/testing/TEST-DESIGN.md` says. Never use an AI key.
4. **Build it.** Use the shared parts for writing, for files and for finding a place. Run the fast check for the area (`CLAUDE.md`)
   while you work. Push. GitHub runs everything, once.
5. **If you changed how text is read,** compare the test topics before and after (`docs/testing/TEST-DESIGN.md`). Explain each changed finding.
   On Linux the tests run only on GitHub, so read the bench result there or ask the coordinator for a run on the PC,
   and fill in `Compared:` when you have it.
6. **A note in `changes/`** if writers will notice, or the `no-notes` label. The user guide waits until the end of 1.0.0.
7. **Have it looked at.** Start a new agent with the `pre-merge-review` skill, the pull request number, the plan's section, and the past faults
   in the same files. Nothing about what you think of it. If `hs.py check` says `security`, start another for that, with the diff and the security
   invariants in `CLAUDE.md`. They run side by side. The one who looks writes their part of the record, and you commit it.
8. **Fix what was serious,** add each input as a case, and have only that looked at again. Once a look finds nothing serious, stop.
   Its other points go in your report, for the list. If you fix one, that fix needs a look too.
9. **`python3 process/hs.py check --github api`** has to pass. Commit first: it checks only commits. Then report: the pull request, what's left
   over, and anything you had to decide.

Three looks with something serious: stop. The design goes back to its plan. Once it's planned again, add `Replanned:` and go on.
For a weakness, the record says `Security look:` only once it's clean. What was found is told to you in your task and nowhere else.
A dependency update from Dependabot is taken over the same way: your own branch, a record, and one look.
One that changes `release.yml` needs Arthur's words too.
A case that turns out wrong is changed by whoever wrote it. That, and any line the plan takes out of an older test, gets a `Case changed:` line.
If you can't start a new agent, stop and ask the coordinator for one. You never look at your own work.
You don't merge, and you don't pick your next piece.
