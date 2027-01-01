# Fix Grammar experiments

Ways of asking the model that were measured with the [Fix Grammar bench](GRAMMAR.md) on the way to what ships. The code
that ran them has been removed, so a variant named below is in the history of this file's commits.

## What ships
One call with the errors-only prompt, after the no-AI checks and with names, code and numbers sent as markers. An answer
that loses a marker or empties a run is asked for once more, and what still can't be used is listed as left out. Each
change it proposes is then shown to the model beside the text as written, in both orders, and is left out when both orders
choose the text as written. A comma or hyphen change needs a no-AI check to agree. Change All takes a change only when it
passed and a no-AI check agrees. A check that only offers what it finds is asked about like any other change. A change of verb form or of number is in Change All too where the grammar of the sentence settles it
(`GrammarCheck.Proof.cs`), as in "can viewed", "the report show" or "these setting". Each
other change is its own suggestion. Changes to neighbouring words stay one.

Natural part, `openai/gpt-6-luna`, three runs, 573 errors. Change All takes no capitals, which measured 65.6% right. It
takes no added article either. In sentences the stricter clipped-text test calls full, added articles measured 95.4%
right [88.4, 98.3] on 80 a run, and the low end does not pass 90. The ones only the looser test lets through measured
78.6% [46.6, 93.9] on 9 a run.

| Measure | Value |
|---|---|
| Errors fixed by what is offered | 64.0% |
| Errors fixed by Change All | 8.1% |
| Change All changes that are right | 98.2% [90, 100] |
| Wrong changes per 1,000 words | 0.42 |
| Changes of taste per 1,000 words | 1.32 |
| Calls per paragraph | 1.41 |
| Cost per topic | about $0.024 |
| Offered changes that differ between runs, per 100 paragraphs | 8.9 |

The tables that stood here were measured with earlier labels and an earlier scorer, so their rows can't be compared with
new ones and have been removed. A row is added here only from a stamped result (commit, labels, scorer version, part and
runs), and a difference is stated only from a paired comparison with its interval.

By kind, on the natural part, three runs: verb or noun number 59 of 59 right, punctuation and apostrophes 46 of 46,
spelling and words 33 of 33, verb form 12 of 12, this or these 3 of 3, a removed word 9 of 12. The proofs were written
after reading failures on this part, so its figures for them lean high. The analysis part, which was not read for them,
has every Change All change right and 40.2% of its planted errors fixed by Change All.

### The obvious-errors gate

`tests/grammar/passages-obvious.jsonl` holds 150 everyday errors any grammar checker fixes. A case passes when Change All
alone puts it right. `FlareAI.Bench grammar --split obvious --check` fails under 95%. It passes 146 of 150. Rules were
written from its failures, so a second set of 42 sentences (`passages-obvious-fresh.jsonl`) was written afterwards. It is
only run and counted, never tuned on: 40 of 42.

## Decided before stamped results, to be retested before anything rests on them
| Kept | Dropped |
|---|---|
| Small request with no style guide, errors-only wording, no-AI checks first, names and code sent as markers, a dropped comma and a capital inside a sentence taken back | One sentence a call, typed edits from the model, counter-examples, a second correction call, a call naming what is left, neighbor blocks, no markers |

In paired tests on the analysis and validation parts, `+sv+sp+each+splow` showed no gain and more harm in Change All on
analysis, and `+kinds` showed no gain on analysis. Both are to be left out unless a new paired test says otherwise.

Two more results from December 28, 2026, both on the natural part with three runs. They used an earlier pipeline
and recorded no paired intervals, so they are leads to retest and not differences to rely on.

- **Why two runs differ.** Offered changes differed between runs in 11.7 of every 100 blocks (520 of 4,463), and all but
  one of those already differed in the model's answer.
  - Added articles led. Four in five of them did not appear in every run.
  - Long blocks changed most, 24 in 100 for those over 60 words and 2 in 100 for those of five words or fewer.
  - No model setting settled it. The gateway took any temperature without passing it on, and a seed changed nothing. With
    effort none, low and high, 42, 47 and 39 of 600 blocks differed, against 47 at the default.
  - Fix Grammar therefore saves its answers. The same text gets the same result until the text, the model, the effort, the
    prompt or the guide text sent with it changes.
- **Clipped text.** Wrong changes per 1,000 words came to 4.14 as it was, 5.39 when the main call was told that a block is
  clipped notes, and 3.52 when code took added articles and subjects out of clipped blocks. Errors offered a fix came to
  59.1%, 56.7% and 57.9%. Code decides what is clipped today, and the call isn't told.

## Agreement between several answers
`grammar-vote` asks for N samples of the same request and keeps a change that at least K of them make identically. Not
adopted: it trims unasked changes a little at three to five times the cost, and agreement is not proof. Three runs,
corrected labels, guard sorting. Each cell is fixed % / unasked per 100 / harmful per 100 / clean passages untouched %.

| K of N | Test (249) | Sealed (822) |
|---|---|---|
| 1 of 1 | 86.6 / 4.1 / 2.3 / 97.0 | 85.8 / 8.4 / 1.8 / 91.6 |
| 2 of 3 | 85.6 / 3.9 / 2.1 / 97.5 | 85.4 / 7.7 / 1.7 / 92.5 |
| 3 of 3 | 82.1 / 2.9 / 0.5 / 98.0 | 77.9 / 5.2 / 0.8 / 94.6 |
| 3 of 5 | 85.2 / 4.1 / 2.0 / 97.5 | 85.6 / 7.6 / 1.4 / 92.5 |
| 4 of 5 | 83.4 / 3.5 / 1.5 / 97.5 | 80.3 / 5.6 / 1.1 / 94.2 |
| 4 of 7 | 85.4 / 3.7 / 1.7 / 97.5 | 85.5 / 7.3 / 1.5 / 92.7 |
| 3 of 5, all 5 must change something | 85.2 / 3.6 / 1.7 / 98.0 | 84.5 / 6.0 / 1.4 / 95.1 |

Unanimous changes put into Change All without the guard still include harmful ones (5 to 7 a run on the sealed part),
mostly in the same passages every run. The gateway made about $0.0027 a topic of 20 paragraphs with one answer, $0.0083
with three and $0.014 with five.

## Corrections our own steps lose
On `e0+w1+det+mask+keep+split+kinds`, three runs, paired 95% intervals.

`+keep-gram` lets a comma go where the grammar says it is wrong (before "that", between a subject and its verb, before a
second predicate, after a word that needs what follows), where `keep` put every dropped comma back. On the natural part,
fixed offered goes 60.4% to 61.3% (+0.9 [+0.2, +1.7]) with wrong changes at 4.7 per 1,000 words both ways. The analysis
and validation parts show no difference.

The runner no longer refuses a whole run when only its first words break the sentence, or when it joins two words. No
measure moves by more than its interval; on the analysis part the refusals fall from 2.7 to 0 a run.
## Recall on errors nobody planted
The natural part (natural key, scorer 4, commit d5476d7d36), three runs, paired by topic with 95% intervals. Base is
`e0+w1+det+mask+keep+split+frame+typed`: 57.3% of errors offered, 3.5 wrong changes per 1,000 words, 0.98 calls.

| Variant | Offered | Wrong per 1,000 words | In Change All, wrong per 1,000 | Calls | Verdict |
|---|---|---|---|---|---|
| `w7` in place of `w1`: an error is what a copy editor corrects, clipped text is style | +4.5 [+2.7, +6.5] | +0.4 [0.0, +0.7] | -0.3 [-0.5, -0.1] | 0.98 | best trade |
| `w7` and `+find4+fulls`, a narrow finding call on whole sentences | +6.9 [+4.6, +9.4] | +1.0 [+0.7, +1.4] | -0.2 [-0.4, 0.0] | 1.64 | more recall, more wrong suggestions |
| `+find4+fulls` | +3.1 [+1.3, +5.1] | +0.8 [+0.6, +1.0] | +0.1 [0.0, +0.2] | 1.64 | drop |
| `+find2`, a broad finding call, one run | +9.4 [+6.0, +13.0] | +6.6 [+5.9, +7.4] | +1.4 [+1.0, +1.7] | 1.97 | drop |
| `w6`, `w7` without the clipped-text rule, one run | +5.6 [+2.9, +8.5] | +1.4 [+1.0, +1.9] | +0.2 [-0.1, +0.5] | 0.98 | `w7` is better |


## Our own checks refusing right fixes
The natural part (scorer 4, commit bd3baf8b, 82,319 words, 573 errors), three runs of one answer, readers' verdicts on
every change. "Wrong" and "taste" are per 1,000 words.

The change guard held a hyphen or a dash between words as a renamed term. Per run it refused 90 right changes, 38
harmful and 6 matters of taste. After the fixes it refuses 13 right and 21 harmful (4 not judged).

| Guard switched off | Offered | Wrong | Taste |
|---|---|---|---|
| none | 65.5% | 0.74 | 1.55 |
| clipped text takes no article or subject | 66.4% | 0.74 | 2.06 |
| no added words a writer didn't ask for | 66.3% | 0.76 | 1.64 |
| dropped commas and capitals put back | 67.4% | 0.81 | 1.62 |

## Routing by type of change
`+route` puts an added article that passed the blind choice into Change All, and shows a comma or hyphen change only when
a code check backs it. `+sort+third` leaves out only a change the blind choice refused in both orders. Offered and worth
showing are shares of the planted errors and of the changes shown.

| Variant | Offered | In Change All | Wrong | Taste | Worth showing | Calls per block |
|---|---|---|---|---|---|---|
| one call | 65.5% | 5.0% | 0.74 | 1.55 | 45% | 0.98 |
| `w1` `+blind+route` | 58.6% | 15.9% | 0.17 | 0.60 | 68% | 1.39 |
| `w1` `+sort+route+third` | 63.9% | 16.3% | 0.43 | 1.30 | 55% | 1.60 |
| `w7` `+sort+route+third` | 67.7% | 16.3% | 0.57 | 1.93 | 48% | 1.73 |
| `w7` `+find4+fulls+sort+route+third` | 68.4% | 17.0% | 0.67 | 2.11 | 46% | 2.42 |

Changes in Change All are right 88% of the time under `w1` `+sort+route+third`, against 80% for the one call.
