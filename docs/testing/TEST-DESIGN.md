# Test design

For whoever writes or reviews a change. The short rules are in `CLAUDE.md` under "Tests and claims".

## Start with obvious cases
You do this before you tune anything and before you use the test VM.

1. Write the sentences a writer would expect the feature to get right, such as "This are wrong." for a grammar check.
2. Write correct sentences that look like the error, such as "Teams shows a notification." and
   "See github.com/contoso/app."
3. Make them a test that runs with no key and no network, in `tests/FlareAI.Core.Tests`,
   `tests/FlareAI.Integration.Tests` or `tests/FlareAI.RuleFixtures.Tests`.
4. Run them with `dotnet test`. Go to the VM when they all pass.

## Make sure each test can fail
You do this for every test you add or change.

1. Prove it can fail, as "Tests and claims" in `CLAUDE.md` says. Then put the code back.
2. Check the result the writer gets, such as the topic text, the finding or the dialog.
3. Don't write an assertion that is always true, such as a count of zero or more.
4. Don't return early, loop over a list that can be empty or swallow an error.
5. Make a missing recording, a skipped check and an inconclusive case fail the test.
6. When a tester or a reviewer finds a false alarm, add its sentence as a case in the same pull request as the fix.

## Changes to shared code
Do this when you change text extraction, block selection, the linter core or anything else many features use.
Run it from the repo root.

1. Build and run the corpus at the base branch (usually `origin/main`), in a second worktree. Add it with
   `git worktree add --detach <folder> origin/main`, using a new folder beside your other worktrees. In that folder run
   `dotnet build tools/FlareAI.Bench -c Release`, then
   `.\tools\FlareAI.Bench\bin\Release\net48\FlareAI.Bench.exe --no-ai --out bench-out\before`
2. Do the same on your branch with `--out bench-out\after`.
3. Compare the two findings files without their `Decision` field. Its values are drawn from a fixed random sequence,
   so one added finding changes later ones. In `pwsh`, set `$before` and `$after` to the two `findings.jsonl` paths.
   ```powershell
   foreach ($f in $before, $after) { (Get-Content $f) -replace ',"Decision":("\w+"|null)\}$', '}' | Set-Content "$f.cmp" }
   git diff --no-index "$before.cmp" "$after.cmp"
   ```
4. Explain every finding that was added, removed or changed in the pull request. Nothing that worked before may stop
   working.
5. Remove the second worktree with `git worktree remove <folder>`.

## Guards and filters
Do this when you add or change anything that refuses, drops or hides a result.

1. Run the same input with the guard on and off.
2. Count the right results it discards and the wrong results it stops. Put both numbers in the pull request.
3. Record what it drops, in the run's output or the diagnostics. Nothing is dropped silently.

## UI, live tests and media
- UI tests. See `src/FlareAI.Flare/CLAUDE.md`.
- Live tests in Flare. See `tests/e2e/README.md`.
- Screenshots and clips. See `tests/e2e/media/README.md`.

## Live model calls
1. Keep the pull request build free of live model calls. It replays recorded answers.
2. Run a live trial by hand, and only when grammar or prompt code changed.
3. Say what the run cost when you report its result.

## Review and quality numbers
- Before a merge, the reviewer follows `.claude/skills/pre-merge-review/SKILL.md`.
- Before you measure or report quality, follow `.claude/skills/measure-quality/SKILL.md`.
