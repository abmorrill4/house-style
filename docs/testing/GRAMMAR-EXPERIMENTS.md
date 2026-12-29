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

