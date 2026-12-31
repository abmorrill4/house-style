# Test design

For whoever writes or reviews a change.

## The rules
How the work goes is in `process/playbook.md`. These say what a good test and a true number are.
- **A window follows House Style's look and Flare's words.** Draw it in the smallest pane, at 1366 by 768 and at 150% and 200% text. The owner sees it when they try the group.
- **What a look needed a harness to find becomes a committed test.**
- **Obvious cases first.** Every feature has a few that run offline and pass before any VM run.
- **Test what must not happen.** Include correct text built to trip the change and near misses, not only the error.
- **Prove a test can fail.** Break the behavior once and see it fail.
- **Undecided means fail.** A missing recording, a skipped check or a swallowed error fails the run.
- **Nothing that worked before may stop working.** For text extraction, block selection, the linter core or other shared
  paths, lint the corpus before and after and explain every changed finding.
- **Guards cost something.** Measure what each guard or filter discards as well as what it stops. Drop nothing silently.
- **Measure on real text at real error density.** Planted errors are for regressions only.
- **A number travels with its set, size, interval and what was tuned on it.** Use the `measure-quality` skill. Call a
  small lead noise, and keep a set nobody reads or tunes on.
- **The pull request build calls no live model.** Run live trials by hand, when grammar or prompt code changes, and say
  what each cost.
- **Slower is a finding.** Measure it against `main` and say so.
- **Behavior you changed in Flare gets a live test,** new or older, in `tests/e2e/tests`, and the record's `Flare:` line names it.
- **Correct yourself.** When a result you reported turns out wrong, say so plainly in your next message.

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

1. Prove it can fail, as the rules above say. Then put the code back.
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
1. **None until `process/log.md` says that Arthur has allowed paid AI.** After that, by hand, within his limit, and say what it cost.
2. Keep the pull request build free of live model calls in any case. It replays recorded answers.

**Made-up answers cost nothing.** This is how to get one:
1. Run the new code once with no answer saved. The live tests' replay keeps the exact request as `<key>.missed.json`, and an ordinary test with
   `ScriptedLlmClient` can write it out.
2. Start a new agent that gets only that request, and have it write the answer in the format the request asks for. Read the answer.
3. Save it under the request's key, beside the odd ones every AI task gets (`OddAnswers`). The test's first lines say it's made up.
4. When the request changes later, an answer that still fits moves to the new key.

A made-up answer shows what House Style does with it. It says nothing about how good a model is, so it never counts in a trial, and a picture
or film of an answer never shows one. A local model is free as well, but a result against a paid one waits.

## Review and quality numbers
- Before a merge, the reviewer follows `.claude/skills/pre-merge-review/SKILL.md`.
- Before you measure or report quality, follow `.claude/skills/measure-quality/SKILL.md`.

## Security scanners
`.github/workflows/security.yml` and CodeQL run on every pull request and aren't required, so read them before a merge. Locally:
- `gitleaks git . --redact` (history) or `gitleaks dir . --redact` (working tree)
- `zizmor --persona auditor --min-severity medium .github` and `actionlint`
- `osv-scanner scan source --lockfile tools/feedback-worker/package-lock.json --lockfile docs-site/package-lock.json`
- `dotnet restore FlareAI.sln`, then `dotnet list FlareAI.sln package --vulnerable --include-transitive` for NuGet

Settings are in `.gitleaks.toml` and `.github/zizmor.yml`.
