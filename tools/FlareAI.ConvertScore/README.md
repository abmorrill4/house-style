# FlareAI.ConvertScore

Measures the convert prompt (`src/FlareAI.Flare/Templates/convert-prompt.txt`) and the rules file importer. A dev tool that
never ships. A model's reply goes through the importer and into a team guide as Import Rules writes it, and the real
linter reads each gold rule's sentences.

## Files
| Path | What it is |
|---|---|
| `guides/` | 12 invented style guides of different kinds. |
| `gold/` | One line per rule: `kind\|id\|rule\|flagged sentences\|correct sentences\|replacement`. `[[..]]` marks the wrong text. Kinds are W word, T term, P pattern, G guideline. |
| `split.json` | 8 development guides and 4 held-out guides. Don't open a held-out guide, gold list or reply while changing the prompt or importer. |
| `cache/` | The model replies and judge answers, so a score reruns offline with no key. |
| `kit.py`, `Program.cs` | The runner, and the scorer on `FlareAI.Core`. |

A rule is usable when the imported rule flags every wrong sentence with the right replacement and flags none of the
correct ones. A guideline is usable when a model judge finds its meaning intact. Scoring assumes the writer selects every
rule that has no warning.

## Run
Needs Python 3 and the .NET SDK. Each guide, model and prompt runs three times.

    python kit.py score --set dev          # offline for a cached prompt
    python kit.py score --set heldout      # totals only

A changed prompt or guide needs new replies. Set `CONVERT_GATEWAY` (an OpenAI-compatible gateway), `CONVERT_LUNA_KEY` and
`CONVERT_CLAUDE_KEY` in the environment, never in a file, then run `python kit.py gen --set dev`. A change to the importer
needs only `score`, though the judge is asked about rows it hasn't seen.

The judge (Claude Haiku) agreed with 30 of 30 random judgments checked by hand, and 9 of 12 sampled "meaning lost" ones.

## Rounds, gpt-6-luna on the development guides
Usable rules as a percentage of 272, with the range over three runs, and misfiring rules per run. A round was kept when the
mean rose by more than the range and misfires didn't rise. Rounds 7 and 8 are fixes made whatever the score did.

| Round | Change | Usable | Misfires | Result |
|---|---|---|---|---|
| 0 | Start | 68.4 (68.0-69.1) | 20.0 | |
| 1 | A name also flags its other capitals and spacings | 71.1 (69.9-72.1) | 28.3 | Reverted, misfires rose |
| 2 | No capital or spacing fixes inside addresses and file names | 68.9 (68.4-69.5) | 15.0 | Gain inside the range, added to round 3 |
| 3 | Rounds 1 and 2 together | 74.1 (72.8-75.0) | 16.7 | Kept |
| 4 | Prompt says when to use Word, Term and Pattern, with examples | 73.8 (73.5-73.9) | 22.3 | Reverted |
| 5 | A Word row's sentence capital doesn't limit it to that capital | 75.2 (73.9-76.1) | 17.3 | Reverted, gain inside the range and misfires rose |
| 6 | Prompt says only when to use Word and Term | 73.3 (72.4-73.9) | 18.3 | Reverted |
| 7 | A wrong form passes over every correct term | 74.4 (73.2-75.0) | 16.0 | Kept (fix) |
| 8 | Contradictions found from examples and two-way swaps | 74.4 (73.2-75.0) | 16.0 | Kept (fix) |

Round 5 is worth another look. It works on the same replies each time, so its gain of 1.1 points is not noise. The added
misfire is "click" now flagging "one-click".
