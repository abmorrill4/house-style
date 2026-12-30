# Fix Grammar bench

Runs Fix Grammar over a fixed set of passages and scores every change by rule, so two runs compare.

## The set
`tests/grammar/passages*.jsonl`, one passage a line. `text` is the element's inner markup, taken from the corpus topic in
`topic`, with each planted error written as `[[kind|typed|fixed~other fix]]`. Errors the source text already had are
marked the same way. `protected` lists text that must not change. The kinds `optional` and `comma` mark changes a reader
would take either way, and they score neither way.

| Part | File and `--split` | Failures may be read |
|---|---|---|
| dev | `passages.jsonl`, `dev` | yes |
| test | `passages.jsonl`, `test` | no |
| analysis | `passages-analysis.jsonl`, `analysis` | yes |
| validation | `passages-validation.jsonl`, `validation` | no |
| natural | `passages-natural.jsonl`, `natural` | yes |
| obvious | `passages-obvious.jsonl`, `obvious` | yes |
| fresh | `passages-obvious-fresh.jsonl`, `obvious-fresh` | no, only counted |

The validation part has been used to choose rules, so it is no final exam. The final set is held outside the repository.

The natural part holds errors nobody planted, at the rate documentation has them, and 29 whole topics (`"whole": true`). In
the other parts `natural` lists the marks that were in the source. Recall is given for natural and planted errors apart, and
the natural one is the result. Findings are in [Why Fix Grammar fails](GRAMMAR-DIAGNOSIS.md).

`tests/quality.json` lists each set with its size and each AI feature with its sets, floor and case files. `QualityTests`
fails when a set on disk and the list differ.

### Labels version
The labels are frozen at **version 2** (28 December 2026, commit d930f4c3). A change to any passages file or to
`judgments.jsonl` raises the number here, says why, and makes older results incomparable. Every result carries the hash of the
labels it used.

| Version | Change |
|---|---|
| 1 | The natural part added, 624 errors |
| 2 | An article is missing only in a full sentence, import errors score neither way, generated text taken out, verdicts on the natural part added. 573 errors |

## Run it
```powershell
dotnet build tools/FlareAI.Bench -c Release
$bench = ".\tools\FlareAI.Bench\bin\Release\net48\FlareAI.Bench.exe"
& $bench grammar --model openai/gpt-6-luna           # replay the recorded replies, no calls
& $bench grammar --model openai/gpt-6-luna --live    # ask the gateway for what isn't recorded
```
The bench measures the pipeline the plugin ships, which is `GrammarPass` and `GrammarEvidence` in `FlareAI.Core`. Other
options are `--split dev|test|screen|analysis|validation|natural|obvious|obvious-fresh|all`, `--runs <n>`,
`--limit <n>`, `--parallel <n>`, `--judge-file <file>`, `--check` and `--update-baseline`. A live run uses the gateway key
kept on this PC (`tests/e2e/README.md`). A failed call is tried again until it answers, and a run with a passage
unanswered writes no summary.

## Results and comparisons
Each measurement writes a new folder under `bench-out/grammar` named for the time, commit and part. `summary.json` and
every line of `scores.jsonl` (counts only) carry a stamp with the commit and a hash of the prompts, the
labels, the scorer version, the part, the run and the time. `passages.jsonl`, with the text of every change, is written
for the dev, analysis and natural parts only.

`grammar-compare <folder> <folder>` compares two saved results passage by passage and refuses results with different labels or
scorer versions. A difference whose interval includes zero reads "no difference".

## Changes the key does not list
`--judge-file <file>` adds every unlisted change to a file that names no variant. Two readers judge each on the sentence it
leaves, and their verdicts go to `tests/grammar/judgments.jsonl`, one `{"key", "reader", "verdict": "ok"|"taste"|"harm"}` a line.
"ok" corrects a real error, "taste" is right either way and counts as unasked.
Two agreeing readers settle a change. Harm is reported as confirmed and unjudged. None seen is reported with its 95% upper
bound.

The bench runs the plugin's own `ActionRunner` with the plugin's gateway settings. `GrammarRequestTests` checks that the
request it sends is the one the plugin sent in the live test `ai-fix-grammar-suggestions`.

## What is counted
A change is a **fix** when it, with its neighbours, turns a planted error into an accepted text. Otherwise it is one of
the harms below, or **unasked**.

| Harm | Rule |
|---|---|
| protected | touches text the passage says must not change |
| wrong-correction | changes a planted error into something that isn't accepted |
| meaning | adds or removes a negation or a modal verb |
| number | changes a number |
| dropped, replaced | loses a word, or puts an unlike word in its place |
| inflected, doubled, spaced, half-split | puts a new mistake into text that was right |
| judged | two readers agreed it does harm |

- **Proposed** is every change the model's answers asked for. **Offered** is what reaches the window, as corrections and
  suggestions. **Change All** is the corrections alone.
- Recall, precision and the unasked and harmful counts per 100 passages are given for each.
- **Edit precision, recall and F0.5** count what is offered. **Wrong changes per 1,000 words** is the measure for clean text.
- **Worth showing** is the share of corrections and suggestion rows that hold a fix and nothing wrong. **Shown per 40** and
  **rows per 40** are what a writer reads in 40 paragraphs.
- **Topics** gives each whole topic's errors, fixes, wrong changes, rows, calls and seconds.
- `missedAt` names the step that lost each error, and `stage` the step a bad change came from.
- **Change All alone** is the share of changed passages with no suggestion rows.

## The ratchet
The feature is built for Luna (`openai/gpt-6-luna`), so that is the one model ratcheted. `--model` takes another, and
adding it to the ratchet is one row in `GrammarBenchTests`.

`tests/baselines/grammar-<model>.json` is the baseline and `tests/grammar/replies/<model>.jsonl` the replies it was
measured on. `GrammarBenchTests` replays them (the plugin's pipeline on Luna), so `pwsh scripts/test.ps1` fails when a number gets worse.

A change to the prompt, the schema or the request settings leaves passages with no recorded reply, and the test says so.
Run with `--live --update-baseline`, read the new numbers and commit both files. A change to a style rule keeps the
recording, because the key leaves out the guide's rules. A change to the scoring or the passages needs
`--update-baseline` only.

What was tried on the way is in [Fix Grammar experiments](GRAMMAR-EXPERIMENTS.md).

## Obvious errors

`--split obvious` runs `passages-obvious.jsonl`, everyday errors any grammar checker fixes, and prints what Change All fixes
by kind with the step that loses each failure. With `--check` it fails under 95%. Run it after any change to Fix Grammar.
Add a case for each everyday error found to slip through.

## The checks alone
`--checks` runs the no-AI checks over the obvious, natural and development sentences, with no model, and prints what they
fix by kind, with and without misspellings (Flare has its own spell check). `tests/grammar/checks-snapshot.txt` lists every
change they make on the natural and development sentences. With `--check` it fails and prints each match gained or lost, and
`GrammarReplayTests` runs it. Read those lines, then run `--checks --update-baseline`. The fresh sentences are left out, so
that working on a rule never shows how it does on them.

## Beside other checkers
`FlareAI.Bench grammar-outside` scores the no-AI checks and, on the same sentences, what LanguageTool and Harper would
change, from their answers in `tmp\grammar-trial\compare` above the repository. It says nothing when that folder isn't
there, and the build doesn't use it.

## Case files
Each check has a case file, `tests/cases/grammar/<check>.json`, and `QualityTests` (in `FlareAI.RuleFixtures.Tests`, so
`scripts/test.ps1` and the `build` check run it) holds the check to it, with no model and no spell checker asked.
`FlareAI.Bench cases` prints the same list, and `--record` adds the spell checker's answers to `tests/cases/spelling.json`.

| The check must have | How |
|---|---|
| 2 sentences it fires on, with the exact correction | `fires` |
| 5 correct sentences no check says anything about | `silent`, a string, or `{"text", "fragment": true}` for a heading or label |
| 3 near misses among them | Each holds what the check changes in `fires`, or the check fires on it once an exception is removed |
| A case for every exception | Removing a negative lookaround, or an antipattern of `grammar-checks.json`, changes at least one sentence's findings |
| A current attack | `definition` matches the check's message, antipatterns and the `GrammarCheck*.cs` files that name it |

The attack writes the silent sentences. `FlareAI.Bench attack <check|all|stale>` sends one model the check's message and one
sentence it fires on, never its code or its cases, and asks for 20 correct sentences likely to trip it. A second vendor's
model, not told why, says which are correct. Those are added to `silent`. One that fires is a bug to fix. It costs about
half a cent a check and needs the gateway key kept on this PC. A change to a `GrammarCheck*.cs` file makes every check
it holds stale, so run `attack stale` last. A tester's false alarm becomes a `silent` sentence in the pull request that fixes it.

Lint rules can take the same form later: one file a guide page under `tests/cases/<layer>`, one entry a rule, a fixture's
Bad and Good pairs as `fires`, `definition` a hash of the guide row, and lookarounds in the row's pattern as the exceptions.


A check that isn't judged right often enough on natural text goes in `GrammarEvidence.Offered`. It becomes a suggestion, and
Change All takes it only where `GrammarEvidence.Proven` agrees.

## Replayed by the tests
`GrammarReplayTests` (in `FlareAI.Bench.Tests`, so `scripts/test.ps1` and the `build` check run it) replays the obvious
errors, the fresh sentences and the three runs of the natural part from `tests/grammar/replies`, with no call made and the
spell checker not asked. It fails when the obvious errors fall under 95%, when any replayed request or spelling question has
no recorded answer, or when the natural set crosses a floor or ceiling of `tests/baselines/grammar-natural-floor.json`.

Those bounds are on the mean of the three runs. Each is the measured mean less (or plus) the widest gap between two single
runs, so that recording again, which draws three new runs, doesn't fail by chance: offered recall 65.0 (runs 63.7 to 65.8),
Change All share 8.3 (8.0 to 8.4), offered precision 70.9 (69.8 to 71.6), wrong changes per 1,000 words 1.95 (1.90 to 2.03).
Change All precision, 98.0 of about 50 changes, is bounded at 96.0, one more wrong change. A replay gives the same numbers
every time, so a fall smaller than the margin passes. Move the bounds up when the numbers rise. After a change
that asks the model something new, record it and commit the replies and `spelling.json`:
```powershell
& $bench grammar --split obvious --live --check
& $bench grammar --split obvious-fresh --live
& $bench grammar --split natural --runs 3 --live
& $bench grammar --live --check
```

## Large sets
A measurement on far more text than the sets above, scored for Harper, LanguageTool with and without its n-gram data, the
checks alone and the full pipeline. The documentation is third-party text, so it stays in a work folder outside the
repository, and only scores come back. The scripts are in `tools/FlareAI.Bench/Grammar/large`.

The work folder holds `clones`, `split.json`, `sets`, `runs`, `miss` and `judge`. `HS_LARGE` names it, and `HS_TOOLS`
names the folder with Harper, LanguageTool, Java and the n-grams. From the repository root, after Release builds of the
bench and CorpusKit:

1. `sh clone.sh <work>` clones the projects of `projects.txt`.
2. `python -I split.py <work>/split.json` puts each project in the open or the sealed half. Read and improve from the open
   half only. Nobody reads a sentence or a single result of the sealed half.
3. `python -I -X utf8 prep.py` and `sh import.sh <work>` make each half's projects.
4. `python -I written_sets.py` lays out `tests/grammar/heldout-*.jsonl`, the written sets, which have an open and a sealed
   half too.
5. `sh run.sh <work>` cuts the blocks and runs the checks and the full pipeline. `outside.py harper|lt|ltn <set>...` runs
   the outside tools. The written sets take `grammar-propose` with `corpus` as their projects folder.
6. `pool.py <work>` pools every proposal into files for readers who aren't told which system made it. Two read each file by
   `readers.md`. `score.py <work> third` writes what a third reader has to decide.
7. `score.py <work> report` writes the tables, with 95% intervals resampled by project.

A right fix by any system is an error for all of them. That can't see an error no system found, so two readers also
proofread a random 3% of the blocks (`miss/sample.json`) and mark errors as the natural passages do, in
`miss/marks-r1.jsonl` and `marks-r2.jsonl`. The report gives the share of those that no system proposed.

The build replays the open halves of the written sets (`--split heldout-obvious-open` and `heldout-correct-open`, held to
`tests/baselines/grammar-heldout-*-floor.json`). The smaller sets above stay as regression cases.

## The confidence table
Fix Grammar shows each fix as High, Medium or Low, from `src/FlareAI.Core/Actions/fix-confidence.json`. For each kind of
fix and source the table holds how many on the open half of the real documentation were right, and how many of the correct
sentences written to draw one were left alone. A kind with fewer than 30 judged cases is marked `thin` and shown as Low
whatever its rate. Never type a number into the table. Make it again after a change to the checks or the pipeline, and
only from the open half:

```
python -I -X utf8 tools/FlareAI.Bench/Grammar/large/score.py <work> key open
& $bench grammar-confidence <work> --live
python -I -X utf8 tools/FlareAI.Bench/Grammar/large/score.py <work> levels
```

The second command prints the table. The third prints what High, Medium and High, and every row do on the open sets, and
the same with the table fitted on half the projects and scored on the other half. A line with no verdict is left out of the
counts, so judge new lines before trusting a table that has many of them.

Kinds that are rare in the first sample are filled from further open-half text in `<work>/sets/open-more*`. Up to 100
lines of each are drawn in a fixed order, and only the kinds under 30 use them. The second command writes the lines that
still need a verdict to `<work>/to-judge.jsonl`. Two readers who see neither the kind nor the source judge each one with
`tools/FlareAI.Bench/Grammar/large/readers.md`, a third settles a disagreement, and the verdicts go in
`<work>/verdicts-open-more.jsonl`.
