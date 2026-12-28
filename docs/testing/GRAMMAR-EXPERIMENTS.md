# Fix Grammar experiments

Variants of how Fix Grammar asks the model, measured with the [Fix Grammar bench](GRAMMAR.md). Each runs behind
`--variant` and none of them ships yet. The plugin's own runner and guard judged every answer. Each number is one run,
so a difference of a few points is noise.

## The best combination, all 313 passages
`e0+w1+det+mask+keep` is a small request with no style guide, the errors-only wording, the no-AI checks first, names,
code and numbers sent as markers, and two changes taken back from every answer (a dropped comma, and a capital changed
inside a sentence).

| | Plugin now | Best |
|---|---|---|
| Errors fixed, proposed % | 74.3 | 80.2 |
| Errors fixed, offered % | 71.0 | 77.8 |
| Errors fixed, Change All % | 57.5 | 64.5 |
| Unasked changes per 100 | 23.0 | 7.7 |
| Harmful changes per 100 | 12.8 | 2.9 |
| Harmful changes in Change All | 4 | 4 |
| Clean passages untouched, of 79 | 56 | 74 |
| Change All alone, % | 55.6 | 72.6 |
| Input tokens a passage | 28,005 | 460 |
| Median seconds a call | 2.5 | 1.7 |
| US$ per passage | 0.0030 | 0.00015 |
| US$ per topic of 20 paragraphs | 0.061 | 0.003 |

On the third held apart, unasked changes went from 22.1 to 11.5 per 100 and harmful from 12.5 to 3.8. On the other two
thirds they went from 23.4 to 5.7 and from 12.9 to 2.4. The wording, the checks and the two taken-back changes were
chosen after reading failures from the whole set, so even the held-apart figures are on the hopeful side.

### Targets
| Target | Result |
|---|---|
| Unasked changes cut by three quarters (6.5 per 100 from 26.2, or 5.8 from the rescored 23.0) | Not reached, 7.7 |
| Harmful changes cut by half | Reached, 12.8 to 2.9 |
| No harmful change in Change All | Not reached, 4 |
| 85% of errors fixed | Not reached, 80.2 proposed |
| 95% of clean passages left untouched | Not reached, 93.7 (74 of 79) |
| Change All alone on three quarters of changed passages | Not reached, 72.6 |

The 26.2 is the first scoring of the baseline. Scoring was then corrected to credit a fix one character off its planted
span, which makes it 23.0 and fixes 74.3% where it read 71.3%.

## Each variant
Measured on Luna on 157 of the tuning passages (`--split screen`) unless said.

| Variant | Fixed % | Unasked /100 | Harmful /100 | Verdict |
|---|---|---|---|---|
| Plugin's request | 73.5 | 24.2 | 12.7 | baseline |
| E0 small request, no style guide | 71.4 | 17.2 | 3.8 | keep. On all 313: 74.8, 15.3, 4.2 |
| E1 errors only, leave-alone list (`w1`) | 68.6 | 12.1 | 1.3 | keep |
| E1 counter-examples (`w2`) | 71.4 | 21.0 | 3.8 | worse than E0 |
| E1 proofreader test (`w3`) | 69.7 | 15.9 | 3.8 | no gain |

The next rows are on top of E0 and `w1`.

| Variant | Fixed % | Unasked /100 | Harmful /100 | Verdict |
|---|---|---|---|---|
| E2 masking | 72.4 | 12.1 | 1.3 | keep, small effect |
| E3 one sentence a call (with the checks) | 74.1 | 15.3 | 7.6 | drop. Half as many calls again, more wrong changes |
| E4 typed edits, each checked against its kind | 70.3 | 12.7 | 1.3 | drop. No gain, twice the time and output |
| E5 checks first | 73.5 | 11.5 | 1.3 | keep |
| E5 and masking | 75.7 | 12.1 | 1.3 | keep |
| E5 and temperature 0 | 73.5 | 11.5 | 0.6 | no clear gain |
| E5 and low effort | 71.9 | 12.7 | 1.9 | a little faster and cheaper, a little worse |

After these runs the checks for a and an and for sentence capitals were widened, and the request stopped listing a glossary term that the text writes with another capital. The list had
made the model capitalize "feature level" about twenty times. That took `e0+w1+det+mask` from 14.4 to 7.7 unasked
changes per 100 on all passages. The rows above were measured before it.

### The checks alone (E5)
`src/FlareAI.Core/Style/GrammarCheck.cs`, rule ids `grammar:*`, not part of Lint Topic yet. With no model, on all 313:
25.7% of errors fixed, no wrong change on the 79 clean passages, 1.4 per 100 technical passages (3 wrong changes in all).

| Check | Planted errors fixed |
|---|---|
| a and an | 21 of 28 |
| Doubled word | 14 of 17 |
| Missing end mark | 16 of 19 |
| Sentence capital | 12 of 18 |
| Misspelling | 22 of 46 |
| Spacing | 5 of 20 |
| Confused word | 3 of 30 |

A looser spelling check that takes any word one letter away found more misspellings but changed tool names
("restic" to "rustic") and made 6.8 wrong changes per 100 technical passages. It stays out. It would have to be a hint
the model confirms. Agreement, verb form, apostrophes, missing words, comma splices, run-ons and fragments have no check.

### A second yes or no call (E6)
One low-effort call for each offered change, on 240 passages with the best combination.

| Change | Held by the guard, said yes | In Change All, said yes |
|---|---|---|
| Fixes a planted error | 22 of 34 | 180 of 185 |
| Harmful | 1 of 2 | 1 of 1 |
| Unasked | 2 of 7 | 7 of 9 |

As a filter it is no use, since it passes the bad changes that reach Change All and drops 5 good ones. As a way to move
held changes into Change All it frees two thirds of the good ones and let one of two harmful ones through. It adds
about one call for each changed passage.

## A product bug found on the way
`RunText.Spaced` gives a run back its leading space unless the answer starts with another character. A fix that removes
the space before a comma right after a link or code (`<code>x</code> , and`) is therefore undone.

## What to try next
Where the errors still missed are, of 369: missing articles (11), run-ons (10), agreement (9), comma splices (9), spacing
(8), a and an (7) and possessive apostrophes (7).

- A prompt that names run-ons, comma splices, missing articles and possessives as errors, with examples. This is the
  largest step left toward 85%.
- A check for a space missing after inline markup, and the `RunText.Spaced` bug.
- The plural written for a possessive ("The contacts details"), which the model reads as a wrong number and makes
  singular. Two of the four harmful changes in Change All.
- Ground truth: about eight of the 24 unasked changes add an article or a verb that the corpus really is missing. Decide
  them by hand before the next comparison.
- A yes or no call to move good held changes into Change All, which the numbers above say would reach the three quarters.
- Run each finalist three times.

## The split set, three runs a variant
Mean on the test part (150 passages until the 100 clean ones were added). Failures are read only on the
development part. `+split` asks a yes or no question about a sentence the answer split and the guard held.

| Variant (on `e0+w1+det+mask+keep`) | Fixed % | Unasked /100 | Harmful /100 | Harmful in Change All | Clean, of 35 | Change All alone % |
|---|---|---|---|---|---|---|
| `+split` | 83.3 | 9.8 | 6.4 | 2.7 | 30 | 69.4 |
| `+kinds+split` | 84.0 | 10.0 | 4.7 | 2.7 | 29.7 | 70.9 |

## Recall: finding the errors Luna misses
One line a variant, added to `e0+w1+det+mask+keep+kinds+split`. Dev is one run, so differences under 2 points are noise.

| Variant | Part | Fixed % proposed / offered | Unasked /100 | Harmful /100 | Calls | US$ | Verdict |
|---|---|---|---|---|---|---|---|
| none (base) | test, 3 runs | 85.8 / 85.1 | 10.0 | 4.4 | 1.03 | 0.00015 | |
| `+sv+sp+each+splow`, each verb and owner as a choice | test, 3 runs | 87.0 / 86.3 | 9.9 | 4.4 | 1.85 | 0.00020 | keep. Agreement 22.7 of 24 from 21.7, possessive 8 of 8 |
| `+sa`, each noun with no article as a choice | dev | 84.6 / 81.3 | 13.4 | 1.6 | 1.55 | 0.00020 | drop, adds "the" where none is needed |
| `+high`, high effort | dev | 85.4 / 82.1 | 7.7 | 1.3 | 1.05 | 0.00018 | small gain, unconfirmed |
| `+list`, errors listed before the corrections | dev | 86.7 / 83.2 | 7.3 | 1.6 | 1.05 | 0.00019 | confirm on test |
| `+w5`, check articles, agreement and sentence ends again | dev | 85.6 / 82.7 | 7.7 | 1.0 | 1.05 | 0.00016 | held, prompt pressure |
| `+again`, a second correction call | dev | 85.1 / 81.6 | 10.9 | 1.6 | 2.05 | 0.00028 | drop |
| `+recheck`, a call that names what is left | dev | 87.8 / 84.0 | 15.0 | 3.2 | 2.26 | 0.00028 | drop, noise |
| `+ctx`, neighbor blocks to read | dev | 83.2 / 79.9 | 8.3 | 1.3 | 1.04 | 0.00017 | drop |
| `+plain`, no tags | dev | 84.6 / 80.8 | 8.3 | 2.6 | 1.06 | 0.00017 | drop |
| `+temp0` | dev | 84.3 / 81.0 | 9.9 | 1.0 | 1.05 | 0.00015 | no gain |
| no `mask` | dev | 82.1 / 78.9 | 7.7 | 1.3 | 1.04 | 0.00015 | drop, masking helps |
| examples of each kind, checklist, finding call, boundary and article calls | dev, earlier base | under +1.5 | +3 to +11 | | | | drop |

## Evidence a correction needs
`ev-*` keeps a change in Change All only with evidence, and offers it as a suggestion otherwise. Test part, 250
passages, three runs, on `+kinds+split`. The rows above the line were measured before track A's checks were merged.

| Evidence | Harmful in Change All | Change All alone % | Change All fixed % | Rows a passage |
|---|---|---|---|---|
| a b c | 1 | 36.3 | 43.6 | 0.30 |
| a | 1 | 26.9 | 34.7 | 0.34 |
| b | 0 | 16.8 | 19.2 | 0.41 |
| c | 1 | 16.9 | 24.5 | 0.39 |
| v (verifier alone) | 1 | 56.3 | 60.3 | 0.20 |
| a b c and v | 0 | 36.3 | 43.6 | 0.30 |
| with track A's checks: none | 3 | 68.9 | 66.9 | 0.15 |
| a b c | 1 | 41.4 | 48.4 | 0.28 |
| a b c nosp (deterministic only) | 0 | 39.8 | 45.7 | 0.30 |
| a b c nosp d | 1 | 51.8 | 57.3 | 0.23 |
| a b c nosp d nostem | 0 | 44.8 | 49.5 | 0.27 |

The three harms without the rule are a space put in the wrong place, a wrong verb form, and a change to protected
text. The verifier agrees with the wrong verb form, and track F found Luna makes its harmful changes the same way
every time, so neither is evidence on its own.


## Precision (track D), test part of 250 passages (135 clean), three runs
Each on `e0+w1+det+mask+keep`. Clean untouched %, unasked and harmful per 100 (proposed), planted errors fixed %.

| Variant | Clean | Unasked | Harmful | Fixed | Calls |
|---|---|---|---|---|---|
| base | 94.1 | 7.7 | 4.7 | 83.5 | 1.01 |
| `+frame` what the text is | 93.6 | 7.5 | 4.1 | 84.9 | 1.00 |
| `+frame+conf` a second call rules on each change | 97.5 | 3.1 | 1.2 | 80.1 | 1.33 |
| `+frame+agree` two calls must agree | 95.8 | 5.3 | 2.1 | 81.3 | 2.01 |
| `+frame+double` agree only on commas and new words | 94.6 | 5.7 | 3.5 | 84.9 | 2.01 |
| `+gate` yes or no call first | 95.8 | 6.4 | 4.3 | 82.2 | 1.38 |
| `+gatel` the same, listing errors | 95.3 | 6.7 | 4.5 | 82.4 | 1.42 |
| `+fsyn` no unrelated word swaps | 94.1 | 7.7 | 3.6 | 82.2 | 1.01 |
| `+fins` no insertion of two or more words | 94.1 | 6.9 | 4.5 | 83.5 | 1.01 |
| `+fdel`, `+fpunct`, `+fname`, `+fcomma` | 94.1 to 94.3 | 7.6 to 7.7 | 4.4 to 4.7 | 83.5 | 1.01 |
| `+frame+fsyn+fpunct` | 93.6 | 7.5 | 2.9 | 83.6 | 1.00 |
| `+frame+low` low effort | 93.3 | 7.9 | 4.5 | 84.2 | 1.01 |
| `+kinds` | 91.4 | 9.6 | 4.1 | 84.2 | 1.01 |
| `+ex` counter-examples | 91.4 | 9.1 | 4.9 | 84.2 | 1.01 |
| `+noerr` says first whether there is an error | 92.1 | 8.1 | 5.1 | 84.5 | 1.01 |
| `+listed` errors listed before the changes | 91.6 | 9.2 | 3.9 | 84.7 | 1.01 |



## Evidence a correction needs
`ev-*` keeps a change in Change All only with evidence, and offers it as a suggestion otherwise. Test part, 250
passages, three runs, on `+kinds+split`. The rows above the line were measured before track A's checks were merged.

## Recall: finding the errors Luna misses
One line a variant, added to `e0+w1+det+mask+keep+kinds+split`. Dev is one run, so differences under 2 points are noise.

| Variant | Part | Fixed % proposed / offered | Unasked /100 | Harmful /100 | Calls | US$ | Verdict |
|---|---|---|---|---|---|---|---|
| none (base) | test, 3 runs | 85.8 / 85.1 | 10.0 | 4.4 | 1.03 | 0.00015 | |
| `+sv+sp+each+splow`, each verb and owner as a choice | test, 3 runs | 87.0 / 86.3 | 9.9 | 4.4 | 1.85 | 0.00020 | keep. Agreement 22.7 of 24 from 21.7, possessive 8 of 8 |
| `+sa`, each noun with no article as a choice | dev | 84.6 / 81.3 | 13.4 | 1.6 | 1.55 | 0.00020 | drop, adds "the" where none is needed |
| `+high`, high effort | dev | 85.4 / 82.1 | 7.7 | 1.3 | 1.05 | 0.00018 | small gain, unconfirmed |
| `+list`, errors listed before the corrections | dev | 86.7 / 83.2 | 7.3 | 1.6 | 1.05 | 0.00019 | confirm on test |
| `+w5`, check articles, agreement and sentence ends again | dev | 85.6 / 82.7 | 7.7 | 1.0 | 1.05 | 0.00016 | held, prompt pressure |
| `+again`, a second correction call | dev | 85.1 / 81.6 | 10.9 | 1.6 | 2.05 | 0.00028 | drop |
| `+recheck`, a call that names what is left | dev | 87.8 / 84.0 | 15.0 | 3.2 | 2.26 | 0.00028 | drop, noise |
| `+ctx`, neighbor blocks to read | dev | 83.2 / 79.9 | 8.3 | 1.3 | 1.04 | 0.00017 | drop |
| `+plain`, no tags | dev | 84.6 / 80.8 | 8.3 | 2.6 | 1.06 | 0.00017 | drop |
| `+temp0` | dev | 84.3 / 81.0 | 9.9 | 1.0 | 1.05 | 0.00015 | no gain |
| no `mask` | dev | 82.1 / 78.9 | 7.7 | 1.3 | 1.04 | 0.00015 | drop, masking helps |
| examples of each kind, checklist, finding call, boundary and article calls | dev, earlier base | under +1.5 | +3 to +11 | | | | drop |

The three harms without the rule are a space put in the wrong place, a wrong verb form, and a change to protected
text. The verifier agrees with the wrong verb form, and track F found Luna makes its harmful changes the same way
every time, so neither is evidence on its own.



## Precision (track D), recovering the recall the ruling call cost, three runs
`+conf` rules on every change in a second call. Old labels, test: `+confdem` (offer a rejected one-word change) added
1.8 unasked for 0.2 of recall, `+confq` and `+conf2` (narrower question, errors named) gave the recall back with most of
the unasked and harm, `+conf3` (two of three) changed nothing at 1.8 calls, `+union` cost 2.3 calls, `+conflow` changed
little. The ruling mostly rejected run-ons, comma splices and fragment joins (`+confs` passes those without a ruling).

Corrected labels. Clean untouched %, unasked and harmful per 100, planted errors fixed %. `keep` is
`e0+w1+det+mask+keep`.

| Variant | Part | Clean | Unasked | Harmful | Fixed | Calls |
|---|---|---|---|---|---|---|
| keep | test | 96.5 | 5.2 | 2.9 | 86.1 | 1.01 |
| +frame | test | 97.5 | 4.7 | 2.7 | 86.8 | 1.00 |
| +frame+conf | test | 98.7 | 1.9 | 0.7 | 81.5 | 1.31 |
| +frame+conf+confs | test | 98.7 | 2.8 | 0.7 | 84.5 | 1.27 |
| +frame+conf+confs+confx+confk | test | 98.7 | 2.8 | 0.8 | 84.5 | 1.20 |
| +frame+conf+confs+confx+confk+confi | test | 98.7 | 3.2 | 1.2 | 84.5 | 1.17 |
| keep | sealed | 92.0 | 8.9 | 2.2 | 86.7 | 1.01 |
| +frame | sealed | 92.9 | 8.0 | 1.9 | 87.4 | 1.00 |
| +frame+conf | sealed | 95.0 | 5.4 | 1.2 | 77.0 | 1.53 |



