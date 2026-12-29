---
name: pre-merge-review
description: Use to review a branch or pull request before it merges, when you brief the subagent that reviews it, and when a change grew after its review. The reviewer builds and runs the change, writes its own inputs to break it, compares the corpus before and after, and reports each blocking finding with an input that reproduces it.
---

# pre-merge-review: build it, run it, try to break it

Reading the diff is not a review. A review that ran the built code has found failures that reading and independent
test sentences both missed.

## Brief the reviewer (author)
1. Start a fresh subagent that didn't write the change.
2. Give it the pull request number, what the change is meant to do and the path of this file.
3. Don't give it your conclusions or your test sentences.

## Review (reviewer)
1. Check out the pull request in its own worktree. Note the commit you reviewed.
2. Build it and run everything. `dotnet build FlareAI.sln -c Debug`, then `pwsh scripts/test.ps1`.
3. Before you read the author's tests, write your own inputs from what the change is meant to do.
   - Correct text built to trip it, at least 20 sentences for a new or changed check.
   - Near misses, such as product names, addresses, commands, UI labels, code and quotations.
   - The error in shapes the author may not have tried, and obvious cases a writer would expect to work.
   - Empty, very long and unusual topics, and no open topic.
4. Run your inputs through the built code. For lint, copy a project from `corpus/v2` to a scratch folder, add your
   topic under `Content`, delete `labels.jsonl` from the copy and run
   `FlareAI.Bench.exe --no-ai --corpus <copy> --out <folder>`, then read `findings.jsonl`. For anything else, write a
   throwaway test in your worktree.
5. If the change touches shared code, compare the corpus before and after ("Changes to shared code" in
   `docs/testing/TEST-DESIGN.md`). Explain every changed finding.
6. Break the change. Undo the fix or disable the new code and run its tests. A test that still passes is a finding.
7. For a UI change, check that its tests ran their bodies, render the pane at short heights with visual styles on and
   look at the picture.
8. For real-Flare checks, run `tests\e2e\vm.ps1 status` first and wait if the VM is in use.
9. Remove your worktree.

## Report
- Blocking findings are a wrong change to correct text, something that worked before and no longer does, a test that
  can't fail, or a broken security invariant.
- Give each finding its exact input, what you expected and what you got.
- Say what you did not run. Unchecked is not a pass.
- Don't fix anything.

## After the review (author)
1. Fix each finding and add its input as a test.
2. Review again if the change grew after the review, including added wording, scope or files.
