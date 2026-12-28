# Fix Grammar bench

Runs Fix Grammar over a fixed set of passages and scores every change by rule, so two runs compare.

## The set
`tests/grammar/passages.jsonl`, one passage a line. `text` is the paragraph's inner markup, taken from the corpus topic
in `topic`, with each planted error written as `[[kind|typed|fixed~other fix]]`. `protected` lists text that must not
change. The kinds `optional` and `comma` mark changes a reader would take either way, and they score neither way.
A third of the set (every passage whose number leaves 2 when divided by 3) is held apart from tuning.

## Run it
```powershell
dotnet build tools/FlareAI.Bench -c Release
$bench = ".\tools\FlareAI.Bench\bin\Release\net48\FlareAI.Bench.exe"
& $bench grammar --model openai/gpt-6-luna           # replay the recorded replies, no calls
& $bench grammar --model openai/gpt-6-luna --live    # ask the gateway for what isn't recorded
```
Other options are `--variant <name>`, `--split dev|held|all`, `--limit <n>`, `--parallel <n>`, `--check` and
`--update-baseline`. Each run writes `summary.json` and `passages.jsonl` (every change and its class) to
`bench-out/grammar/<name>`. A live run uses the gateway key kept on this PC (`tests/e2e/README.md`).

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

- **Proposed** is every change the model's answers asked for. **Offered** is what reaches the window, as corrections and
  suggestions. **Change All** is the corrections alone.
- Recall, precision and the unasked and harmful counts per 100 passages are given for each.
- **Change All alone** is the share of changed passages with no suggestion rows.

## The ratchet
The feature is built for Luna (`openai/gpt-6-luna`), so that is the one model ratcheted. `--model` takes another, and
adding it to the ratchet is one row in `GrammarBenchTests`.

`tests/baselines/grammar-<model>.json` is the baseline and `tests/grammar/replies/<model>.jsonl` the replies it was
measured on. `GrammarBenchTests` replays them (the plugin's request and the best experiment, both on Luna), so `pwsh scripts/test.ps1` fails when a number gets worse.

A change to the prompt, the schema or the request settings leaves passages with no recorded reply, and the test says so.
Run with `--live --update-baseline`, read the new numbers and commit both files. A change to a style rule keeps the
recording, because the key leaves out the guide's rules. A change to the scoring or the passages needs
`--update-baseline` only.

## Baseline
The plugin's request on Luna, 313 passages with 369 planted errors, one run.

| | Luna |
|---|---|
| Planted errors fixed (proposed / offered / Change All), % | 74.3 / 71.0 / 57.5 |
| Unasked changes per 100 passages | 23.0 |
| Harmful changes per 100, proposed | 12.8 |
| Harmful changes in Change All | 4 |
| Precision, proposed, % | 72.7 |
| Clean passages untouched, of 79 | 56 |
| Change All alone, % of changed passages | 55.6 |
| Suggestion rows per passage | 0.31 |
| Median seconds a call | 2.5 |
| US$ per passage | 0.0030 |

Variants are in [Fix Grammar experiments](GRAMMAR-EXPERIMENTS.md).
