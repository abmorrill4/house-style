# House Style playbook
Version 1

How a change gets from an idea to a writer, and how each fault makes the next change better. Everyone reads this page.
Each stage has a skill with its steps. The skills call one tool, `process/hs.py`, and what it refuses doesn't go on.

## The stages
| Stage | Skill | Starts when | Ends when | Leaves behind |
|---|---|---|---|---|
| Choose | `run-the-work` | A message, a finished task or a fault arrives | `hs.py next` names the pieces and `hs.py brief` writes each brief | The list |
| Plan | `plan-a-piece` | A piece has no plan. A small fix needs none | `hs.py plan` passes | The plan file |
| Build | `build-a-piece` | A brief arrives | The change does what its cases say, and the ordinary tests pass on GitHub | The branch and its record |
| Look | `pre-merge-review` | The builder says it's done | `hs.py check` passes, then `hs.py merge` | The record's looks |
| Flare | `run-the-work` | It's merged. An urgent fix does this before its merge | The live tests in its record pass on the merged build | The Flare results |
| Release | `release-house-style` | Arthur says yes to a version | `release.ps1` passes and publishes | The release |
| Fault | `fix-a-fault` | Something is wrong in merged code | The fix is merged, with a `Fault:` line in its record | The record |

A **piece** is one row on the list. A **group** is one plan file, and it's finished when all its pieces passed in Flare.
A **small fix** repairs one fault, adds no window and no new way to change files.

## Who decides
**Only Arthur:** starting 1.0.0, a new feature, a release, money, deleting, a license or a machine, any change to updates, the
installer, signing or the release steps, and leaving a piece out of 1.0.0. His yes is his own message.
**The coordinator,** the Claude in his channel, decides the rest and tells him which way it went.
**Builders** build and never merge. **Whoever looks** didn't build it, and doesn't fix it.

## Rules for every stage
1. **Couldn't check means stop.** So does a missing record, a skipped test or a tool that won't run.
2. **Never raise a limit, and never run again until it's green.** A test that passes the second time is a fault.
3. **No guessed waits.** Wait for the thing itself, with the shared helper.
4. **Side by side unless something real is in the way:** a piece it waits for, a file someone has open, or the one Flare.
5. **Run each thing once.** GitHub's result for a commit is the result. Nobody runs all the ordinary tests again to be sure.
6. **Push after every step,** with a run still going only when nothing waits for its result. A machine can disappear.
7. **The plan wins** over the list, and this page wins over both on how to work. Say so when they differ.
8. **Everything here is public.** No writer's words, no names, no private paths.
9. **A security weakness** goes to Arthur and a private advisory. Whoever fixes it is told in their own task. Nothing about it goes
   in a commit, a record, an issue or a test name.
10. **No paid AI** until `process/log.md` on `main` says that Arthur has allowed it. Tests use saved or made-up answers
    (`docs/testing/TEST-DESIGN.md`). What needs a real one waits in step 13 of the list, and its feature is merged switched off.
11. What the plug-in's code must never do is in `CLAUDE.md`, under Hard constraints and Security invariants.

## The record
Every change except documents and pictures (code in `docs/` or `site/` counts as code) adds one file, `process/records/<last part of the branch name>.md`. `hs.py check` reads it.
```
Piece: 9.3
Kind: feature | fix | rework | tests | tooling | dependency | release | revert
Playbook: 1
Plan: 04 | none, small fix (when no plan names it)
Cases: <the commit with the cases> | none, <why>
Compared: 12 changed findings | not needed
Look: <commit>, serious 1, other 1
Look: <commit>, serious 0, other 0
Security look: <commit>, clean | not needed
Flare: lint-menu, fix-all-code | none, <why>

## Look 1
By: a new agent, <its model>
Tried: <the inputs>
Broke on purpose: <what, and which case failed>
Not checked: <what>
- serious: <what goes wrong>, shown by: <the input>
- other: <what>, shown by: <what>
```
Lines for when they apply, each above the empty line:
```
Case changed: <file, or a folder of saved answers such as tests/e2e/tests/ai.recording/>, <why>
Skipped: cases | compared | flare | prompt, <why>
Fault: <issue>, private or no issue | <cause> | <found by> | <should have been caught by> | <came in with> | <design, type, build check, test or words>: <what changed>
Arthur: <date>, “<only the words of his yes, because this is public>”
Replanned: <commit>, <the belief that was wrong>, <what showed it>
Reverts: <the merge it takes back>
```
A fix needs a `Fault:` line for each fault, and so does a feature that carries one. The names for causes, finders and checks are at the top of `process/hs.py`, and it lists them when one is wrong.
A merge taken back exactly needs no cases and no looks.

## What the tool refuses, and the fault behind it
| Rule | It refuses | Because |
|---|---|---|
| `form` | No record, one with gaps, or one that changes another's | 72 of the 75 changes merged from December 24 to 31 left no review that names the version it read |
| `playbook` | A record written for an older version of this page | Sessions work for hours from an old copy |
| `cases` | A feature or fix whose cases didn't fail first, and any older test changed without a reason | Tests that could not fail (#614, #632) |
| `look` | A change nobody else looked at, or that grew after the last look | 89 of 180 faults were found after the first look |
| `security` | Risky code, or a script that runs on Arthur's PC, without a security look | A file in a shared folder could decide what runs |
| `arthur` | A change to updates, installer, signing or release without his words | One bad update can't be repaired by another |
| `compared` | A change to how text is read, with no before and after | Fixes that broke other text (#616, #612) |
| `flare` | A live test that doesn't exist | AI was broken in 0.3.18 and nothing offline showed it |
| `paid`, `prompt` | A job or script that could ask a paid AI, and new words in a prompt writers use today, until Arthur allows it | It costs money, and nobody can see what new words do to real answers |
| `waits` | A new fixed wait in a test or script | Slow tests that fail on a busy PC (#626, #652) |
| `fault` | A fix that teaches nothing, or a cause met before with no check changed | 16 of 90 faults repeated a cause already met |
| `list` | A merge nobody approved, one before what it waits for has passed in Flare, or one that touches a file `main` changed since | Work built on a part that didn't hold |
| `plan` | Handing out a piece with an open question, one that Flare hasn’t answered, no hostile reader where files change, or no guard on a shared part | Over half of 180 faults could have been listed or drawn before building |
| `tool`, `size` | A changed tool without its cases, or a page nobody would read | A checker nobody checks, and CLAUDE.md at 3,600 words |

## Getting better
**Each fault** changes something, the strongest that works: the design, a type, a build check, a test, and words last. The second time a
cause appears, words aren't enough. The new check is shown failing on the fault that taught it.
**After each finished group, each release and at most 40 merges** the coordinator looks back:
1. Run `measure.py rows` for the changes since the last look back, `measure.py compare` with the ones before, and `hs.py numbers`.
2. Change at most three things. The check that missed the most comes first, then the longest wait.
3. A check that caught nothing in 40 merges goes, or moves to the nightly run. Its first missed fault brings it back.
   Checks for lost text, security, signing, updates and Arthur's yes always stay.
4. Write what changed and why in `process/log.md`, with `- Looked back <date> at <commit>`. Raise the version above when a step changed.

**A change to this page, a skill or the tool** is a change like any other: its own record, its own cases and someone else's look.
A changed stage is also tried by a new agent that has only the skill and one piece. Where it guesses, the words change.
