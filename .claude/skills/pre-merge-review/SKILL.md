---
name: pre-merge-review
description: Use to review a branch or pull request before it merges, when you brief the subagent that reviews it, and when a change grew after its review. The reviewer builds and runs the change, writes its own inputs to break it, compares the corpus before and after, and reports each serious finding with an input that reproduces it.
---

# Pre-merge review

Reading the diff is not a review. A review that ran the built code has found failures that reading and independent
test sentences both missed.

**Rule.** The repository is public. Build and run only branches we pushed to `abmorrill4/house-style`. For a pull
request from a fork or an outside contributor, read it only, run nothing from it and say so in your report.
`gh pr view <n> --json isCrossRepository,author` shows where it comes from.

## Brief the reviewer (author)
1. Start a fresh subagent that didn't write the change.
2. Give it the pull request number or the branch, what the change is meant to do and the path of this file.
3. Don't give it your conclusions or your test sentences.

## Review (reviewer)
1. Check out the branch in a detached review worktree, `git fetch origin` then
   `git worktree add --detach ..\worktrees\review-<n> origin/<branch>`. Note the commit you reviewed.
2. Build it. `dotnet build FlareAI.sln -c Debug`. Don't run every test: read GitHub's result for that commit with
   `gh api repos/abmorrill4/house-style/commits/<commit>/check-runs`. No finished run means you can't pass it.
3. Before you read the author's tests, write your own inputs from what the change is meant to do.
   - Correct text built to trip it, at least 20 sentences for a new or changed check.
   - Near misses, such as product names, addresses, commands, UI labels, code and quotations.
   - The error in shapes the author may not have tried, and obvious cases a writer would expect to work.
   - Empty, very long and unusual topics, and no open topic.
4. Run your inputs through the built code. For lint, copy a project from `corpus/v2` to a scratch folder, add your
   topic under `Content`, delete `labels.jsonl` from the copy and run
   `.\tools\FlareAI.Bench\bin\Debug\net48\FlareAI.Bench.exe --no-ai --corpus <copy> --out <folder>`, then read
   `findings.jsonl`. The bench lint reads only elements, so it reports nothing for text that sits directly in the
   topic body. For input the bench can't read, and for anything else, write a throwaway test in your worktree against
   the built Core.
   - Agents share a scratch folder. Keep helper files in a folder of your own named for the review, and never run a
     script you didn't write in this review.
5. If the change touches shared code, compare the corpus before and after ("Changes to shared code" in
   `docs/testing/TEST-DESIGN.md`, which has the commands). Build the "before" side in a second detached worktree on
   the base branch, the same way, and remove it after. Explain every changed finding.
6. Check "Prove a test can fail" (`docs/testing/TEST-DESIGN.md`). Undo the fix or disable the new code and run its tests. A test that
   still passes is a finding. If undoing the whole change stops the tests compiling, disable one piece of the new
   behaviour at a time.
7. For a UI change, check that its tests ran their bodies. For a pane change, look at it at short heights with visual
   styles on. In a throwaway test set up the pane as `tests/FlareAI.Flare.Tests/NarrowPaneTests.cs` does, call
   `Application.EnableVisualStyles()` first, give it a short height, save `DrawToBitmap` as a PNG and look at it.
8. For real-Flare checks, follow "The Flare VM" in `tests/e2e/README.md`. An agent in the cloud asks the coordinator for them instead.
9. Remove your worktree.

## Report
Fill in one look in the change's record, `process/records/<last part of the branch name>.md`, in the form that `process/playbook.md` shows, and return it to the
session that asked, which commits it. Change nothing else. A security weakness never goes in the record: tell that session only.
- Serious is anything that
  - crashes
  - loses or corrupts a writer's text, a wrong change to correct text included
  - leaves a feature not working
  - breaks something that worked before
  - breaks a hard constraint or a security invariant in `CLAUDE.md`
  - adds a test that can't fail
- One line for each finding, starting `- serious:` or `- other:` and ending `shown by:` and the input or what you saw. What nothing shows is
  left out. The counts after `Look:` match those lines. `By:` says it was a new agent, and its model.
- Say what you did not run. Unchecked is not a pass.
- Don't fix anything.

## After the review (author)
1. Fix each finding and add its input as a test.
2. If anything was serious, or code changed since the look, it needs another. `hs.py check` refuses it otherwise.
3. The next look covers only what changed since that commit (`git diff <reviewed>..HEAD`) and the one risk it adds.
4. A look that finds nothing serious ends it. After three that did, the design goes back to its plan.
