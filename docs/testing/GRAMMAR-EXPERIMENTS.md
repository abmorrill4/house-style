# Fix Grammar experiments

Variants of how Fix Grammar asks the model, measured with the [Fix Grammar bench](GRAMMAR.md). Each runs behind
`--variant` and none of them ships yet.

The tables that stood here were measured with earlier labels and an earlier scorer, so their rows can't be compared with
new ones and have been removed. A row is added here only from a stamped result (commit, labels, scorer version, part and
runs), and a difference is stated only from a paired comparison with its interval.

## Decided before stamped results, to be retested before anything rests on them
| Kept | Dropped |
|---|---|
| Small request with no style guide, errors-only wording, no-AI checks first, names and code sent as markers, a dropped comma and a capital inside a sentence taken back | One sentence a call, typed edits from the model, counter-examples, a second correction call, a call naming what is left, neighbor blocks, no markers |

In paired tests on the analysis and validation parts, `+sv+sp+each+splow` showed no gain and more harm in Change All on
analysis, and `+kinds` showed no gain on analysis. Both are to be left out unless a new paired test says otherwise.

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
