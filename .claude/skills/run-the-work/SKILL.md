---
name: run-the-work
description: Use when you coordinate House Style, that is when a message, a finished task, a Flare result or a fault arrives, after a restart, and at each scheduled look. Says which piece starts next, how it's handed out, merged and tried in Flare, and what makes you act.
---
# Run the work
Read `process/playbook.md` first. You write no product code. Work from a fresh copy of `main`, never from a builder's branch.
The list, the plans and the Flare results are in the coordinator's private folder. Its note says where.

## Each time something arrives
1. **Look.** `python3 process/hs.py watch --flare <results> --list <list> --github api`. It starts from the last look back. Do what the table below says, top line first.
2. **Merge what's ready.** For each branch whose builder says it's done:
   `python3 process/hs.py merge <branch> --list <list> --flare <results>`. If it passes, compare any `Arthur:` line with his real message, then merge
   exactly the commit it names. One at a time. GitHub refuses if its required checks aren't green. `security` and `CodeQL` aren't required, so read them, and fix what they find first. If `main` breaks, take the merge back first
   (`Kind: revert`, no row needed), then fix it. A pull request can't merge while `main` has changed one of its files, so tell its builder.
3. **Try it in Flare.** Ask for the live tests named in the merged records, on the merged build, together in one run. The result goes
   in the Flare results as one line, `{"commit": "…", "kind": "merge", "results": {"lint-menu": "pass"}}`, with `night` for a night's run and
   `again` for a second try. Every night with a merge, all live tests run, without paid AI. An `ai-` test that has no saved answer says
   `"no paid AI"` in place of pass or fail, and what it should show counts as not tried.
   What a Flare sitting found goes somewhere else: `tests/e2e/probes/answers.json` in the repository, by a pull request, as
   `{"S1-09": {"answer": "yes", "seen": "…"}}`, with `no` and `couldnt-tell` as the other answers. Pieces wait for it there.
4. **Start what can start.** `python3 process/hs.py next --list <list> --plans <plans> --flare <results> -n <builders>`.
   For each piece it names, `python3 process/hs.py brief <piece> --list <list> --plans <plans>`. That is the whole brief (`--look` only shows it). Attach
   Arthur's message. Start them all at once, one task each, and fill in "Who has it". When a task
   names another branch, put that name under "Branch" for each of its pieces. Where it says a plan or an approval is missing, start
   a planner with `plan-a-piece`, or ask Arthur once for the whole group. Put the files a planner reports on the list, because the tool
   keeps two builders apart by them.
5. **Write it down.** The list, then the progress page. When a task ends, note what it used, from its own session's details:
   `python3 process/hs.py note <piece> used "<tokens>, <model>" --list <list>`. The tool adds handing out, refusals and merges by itself. Tell Arthur when a group is ready to try, something needs him, or it's stuck.

Anything you start yourself (a fix, a tool or playbook change) gets a row on the list first, with `coordinator` as its approval. A feature needs
Arthur's message there.

**How many builders.** Start with three. After every ten merges add two, up to twelve, if nothing waited for you to merge it and no usage limit
was met. Above twelve, `FindingsPanel.cs` and `ActionRunner.cs` have to be split first. Planners don't count, since they change no code.
The tool never picks two pieces that change the same file. A branch that holds a fix and a feature is a feature, with a `Fault:` line.

## What makes you act
| `watch` says | Do |
|---|---|
| `main`, `flare` | It's a fault. The fix comes first, and `next` puts a new one on top. After two failed nights in a row the tool lets only fixes start and merge |
| `skipped` | Get the missing step done now, on the merged code. It's a fault of the process, so it gets a `Fault:` line too |
| `frozen` | Finish the urgent release. Nothing else starts or merges |
| `untried` | Ask for the Flare run. Nothing that waits for it starts |
| `stuck` | One message to its task, noted on the list. Still quiet at the next look: stop that task, start a new one on the same branch. The second time, stop the piece and tell Arthur. Each time: `hs.py note <piece> stopped` or `"passed on"`, and why |
| `old copy` | Tell the builder to bring in `main` and read `process/log.md` |
| a piece that waits for paid AI | Nothing. When Arthur allows it in his own words, one pull request adds `Paid AI allowed <date>: <his limit>` to the log |
| `overridden` | Read the reason. A third skip of one rule goes to the next look back |
| `rerun` | A test passed the second time. It's a fault |
| `look back` | Do it, as the playbook says |
| couldn't read | Find another way to read it before the next merge |

## A new idea
Look for it on the list and in the open issues. If it's new, add a row: what it gives a writer, its group, what it waits for, its files.
A question from Arthur isn't yet a yes. If the row changes what 1.0.0 is, ask him once.

## A finished group
A new agent looks at how its pieces work together and at its security, and uses each feature by hand in Flare on a copy of a project, AI features on saved answers. It
follows `tests/e2e/features/<plan number>.md`, under 60 lines: for each feature what it does, every way in, the steps, what proves it
(the saved topic, not a message) and the traps. The builders fill it in from the plan. The first is Add Alt Text. If it doesn't cut false
reports there, drop the page. Then Arthur tries the group, you look back, and `- Tried group <number> <date>` goes in the log.
