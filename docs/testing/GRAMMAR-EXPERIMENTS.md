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
