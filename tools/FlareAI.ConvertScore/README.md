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
| `gold/must-not.txt` | Sentences no imported rule may flag, checked against every guide. |
| `gold-changes.log` | Every change to the guides, gold lists and test sentences, with why. Add a line for each. |
| `regress.py`, `regress/`, `team-guide/` | Lints the corpus with main's engine and this branch's, with the starter rules and a sample team guide, and prints every difference. |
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

## Second climb
Rounds that change the importer or engine rescore the same replies, so any difference is the change itself.

| Round | Change | Usable | Misfires | Result |
|---|---|---|---|---|
| 0 | Start | 74.4 (73.2-75.0) | 16.0 | |
| 1 | Advice that names a wrong and a right form becomes a check | 74.3 (73.5-75.0) | 16.7 | Reverted |
| 2 | Example rows of each Type in the prompt | 75.2 (73.5-77.2) | 20.0 | Reverted, misfires rose |
| 3 | Closing self-check line in the prompt | 74.3 (71.0-76.5) | 18.3 | Reverted |
| 4 | A second paste that asks the model to check its table | 75.1 (73.9-76.8) | 20.7 | Reverted |
| 5 | Sentence capitals don't limit a word; no swap at the end of a hyphenated word | 76.1 (74.6-76.8) | 15.0 | Kept |
| 6 | A rule and its exception aren't contradictions | 76.3 (74.6-77.2) | 15.0 | Kept (fix) |
| 7 | A product name is flagged in any other capitals | 78.7 (76.8-79.8) | 15.0 | Kept |
| 8 | A punctuation rule skips the first mark of an operator such as `!=` | 79.7 (77.9-80.5) | 12.3 | Kept, fewer misfires |

Rounds 1 to 4 were four in a row with no gain, one past the planned stop. Rounds 5 and 6 were asked for by name.

After the second climb, three runs: luna 79.7 on development and 82.6 held-out, Claude Sonnet 84.6 and 86.8.

Imports were then moved onto Add Rule's rule writer. On the same replies: luna 79.7 (13.0 misfires) and 83.0 held-out,
Sonnet 85.2 and 86.8. The effort table below was measured before the move.

## Stricter score
A review found imported rules flagging ordinary prose and lower-casing product names, which the rounds above couldn't
see. Their scores ignored capitals in replacements and had few sentences that must stay unflagged. The score now matches a
replacement exactly and adds `gold/must-not.txt` to every guide. Same replies, three runs, usable % (misfiring rules):

| | luna development | luna held-out | Sonnet development | Sonnet held-out |
|---|---|---|---|---|
| Before the fixes | 79.7 (13.0) | 84.0 (4.3) | 84.7 (12.0) | 87.5 (2.3) |
| After | 71.2 (12.7) | 80.2 (5.3) | 80.6 (14.0) | 84.4 (3.3) |

The fall is the price of generating no spellings for names made of ordinary words, and of matching a capitalised word as
written. The rounds that did otherwise were reverted: sentence capitals and the compound guard (round 5), names in any
capitals (round 7), and the guard on capital and spacing fixes inside addresses (round 3).

## Existing guides
`python regress.py` must show only removed false flags for an engine change to be kept. With the sample team guide, the
differences from main are a term no longer flagged inside itself ("Online Banking"), a capitalised short name no longer
flagging the ordinary word ("portal"), "!=" no longer flagged, and a team row now beating an unchanged starter row
("whitelist" suggests the team's word). The last is what "Your rule will be used instead" means in Import Rules.

## Reasoning effort, gpt-6-luna
`--effort` sets it. One run each on the development guides, against three runs at the default.

| Effort | Usable | Misfires | Completion tokens a guide | Seconds a guide |
|---|---|---|---|---|
| none | 72.8 | 28 | up to 3,600 | about 10 |
| default | 79.7 | 12.3 | up to 6,700 | about 30 |
| max | 77.2 | 11 | 45,000 to 70,000 | about 370 |

Nearly all of the max reply is reasoning. With an output limit of 32,000 it used the whole limit and wrote no table on any
of the 8 guides. `CONVERT_CAP` raises the limit the kit asks for. No reply was cut off at the default.

## How far to trust these numbers
- The same agent wrote all 12 guides and gold lists, then changed the prompt, importer and engine. The held-out set was
  first committed on 2026-12-25 (4109a6b) in one commit with the rest, so git history can't show it stayed unread. Its
  changes since are in `gold-changes.log`.
- Claude wrote the guides, the gold lists and the test sentences. No writer's real style guide is in the set, and a
  change can fit the habits of whoever wrote both sides.
- 47 of the 272 development rules (13 of 96 held-out) are already flagged by the starter rules before any import. They
  count as usable when the right words are flagged with the right replacement, whoever flags them, so the score
  overstates what an import adds. Only imported rules count as misfires.
- A model judges which gold rule a row carries and whether a guideline keeps its meaning. Hand checks agreed with all
  30 random judgments and 9 of 12 "meaning lost" ones.
- Scoring assumes the writer selects every rule that has no warning.
- Several kept changes match cases the test sentences happen to include. The held-out gain is smaller than the
  development gain (luna 2.0 against 5.3 in the second climb).
