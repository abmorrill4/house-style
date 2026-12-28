# Why Fix Grammar fails

What Fix Grammar gets wrong on Luna, where in the pipeline each failure starts, and how far each number can be trusted. The
set and the commands are in [Fix Grammar bench](GRAMMAR.md).

Unless a table says otherwise it is the variant `e0+w1+det+mask+keep+kinds+split`, three runs, "a run" is the mean of
those runs, and square brackets hold a 95% interval resampled by passage. "Planted" errors were put in by a script.
"Natural" errors were in the documentation already.

## Planted errors flatter the result
At commit 9f080d8d, scorer version 1:

| Share fixed, % | Analysis, planted (754) | Analysis, natural (79) | Validation, planted (765) | Validation, natural (86) |
|---|---|---|---|---|
| Proposed | 93.5 | 67.1 | 93.8 | 60.8 |
| Offered | 92.4 | 66.3 | 93.0 | 59.7 |
| Change All | 69.5 | 36.7 | 69.3 | 36.4 |

Planted recall is a regression test. Natural recall is the result.

<!-- natural -->

## How far the numbers can be trusted
**Labels.** Blind readers marked the passages without seeing any output. A second blind reading of the test part changed 68
passages of 249 and moved every measure by 0.6 points or less, except harmful changes (0.4 to 0.8 per 100 more). A second
reading of the two larger parts changed 40 and 64 passages and moved unasked changes by 0.2 to 0.6 per 100 and clean
passages not at all.

**The scorer.** Two blind readers judged every change the key does not list in three analysis runs, with 60 fixes and 30
optional changes mixed in. They gave the same verdict on 156 of 180.

| Scorer's class, a run | Harmful | Taste | Correct | Split or partial |
|---|---|---|---|---|
| Harmful, 14.0 | 5.3 | 1.3 | 5.7 | 1.7 |
| Unasked, 28.7 | 7.7 | 15.0 | 2.7 | 8.3 or fewer |

- Both confirmed 59 of the 60 fixes, and split on the other.
- Harm both readers agree on is about 13 changes a run, 1.6 per 100 passages. More of it hid under "unasked" than under
  "harmful", mostly as a word put in beside one that already did its work ("lists summarises", "make makes").
- The verdicts are in `tests/grammar/judgments.jsonl`, and the scorer uses them from version 3.

**Sample size.** Passages differ from each other more than runs do, so more runs don't replace more passages. Telling 5.6
unasked changes per 100 from 3 takes about 550 passages with three runs. Harmful 4.1 from 2 takes about 575, and clean 94%
from 97% about 315 clean passages. The 249 test passages can't settle any of these.

**Consistency.** The offered changes differ between three runs of one variant in 126 of 828 analysis passages, 15%. Of the
missed errors counted, 79% come from passages that fail in every run. Harmful changes are less steady: 29% come from
passages that fail every time, and none of those in Change All do.

**Why the test part scores better than validation.** The mix differs, not the difficulty of like passages. Table cells draw
21 bad changes per 100, passages with fragments, joins, missing words or noun number 16, passages with code 17, and plain
paragraphs without those kinds 6.

## Where planted and mixed failures start
Analysis part, scorer version 1. Each missed error and each bad change is given to one step.

| Error not fixed by Change All, a run | Count |
|---|---|
| Held as a suggestion by the rule that sorts changes | 193 |
| Luna was asked and proposed nothing | 36 |
| No check pointed at it | 20 |
| Left out of the window | 14 |
| Luna proposed another fix | 8 |
| Lost to markup, spacing or validation | 3 |

| Bad change, a run | From Luna | From the no-AI checks |
|---|---|---|
| Unasked | 40 | 1 |
| Harmful | 16 | 2 |
| Harmful in Change All | 3.3 | 1 |

So the sorting rule limits Change All, and Luna's own proposals make nearly all the bad changes.

## What missed errors share
Share missed on the analysis part. A row whose interval clears the average is a cause worth work.

| Feature | Missed, % | Compared with |
|---|---|---|
| Missing word | 28 [18, 42] | 9 to 10 overall |
| Error beside markup | 32 [20, 48] | 9, and 10 expected from its kinds |
| End mark | 20 | |
| Fragment | 17 | |
| Table cell | 18 | |
| End of the passage | 18 | |
| Passage with code | 17 | 8 without |
| Two or more marked-up spans | 16 | 10 |

Length of the passage and number of errors in it make no difference. Masking the markup is not the cause of the misses
beside it: without the mask they are 39%.

## What bad changes are
Read by hand on the analysis part, a run:

| Pattern | Count |
|---|---|
| Taste, or a right change the key lacked | 30 |
| Other | 9.3 |
| Fragment or joined sentences reworded | 8.7 |
| A missing or hidden word guessed | 5.3 |
| End mark or join misread | 4 |
| From the no-AI checks | 2 |
| Space beside markup | 1.3 |

## What was tried to confirm a cause
Difference from the main variant per 100 analysis passages, paired by passage.

| Change | Missed | Unasked | Harmful | Reading |
|---|---|---|---|---|
| No mask over markup | +0.8 [-0.2, 1.9] | -0.8 [-1.9, 0.4] | -0.5 [-1.2, 0.1] | no difference shown |
| Asked sentence by sentence | +4.0 | +4.2 | +6.5 | worse, all three clear of zero |
| No tags in the request | | +1.9 [0.4, 3.5] | | worse |
| No kinds in the answer | | | | no difference shown |
| No-AI checks alone | 54.9% fixed | 0.2 per 100 | 0.4 per 100 | the checks carry over half of the planted errors |

Two causes were found here and have been fixed. A sentence run that ended after a bold or code span was thrown away whole
when Luna split a joined sentence, and a missing "be" was read as a wrong verb form.

## Repeat it
Run the bench on a part, then read `missedAt` and `stage` in `passages.jsonl`. `grammar-rescore` scores saved runs again
under changed labels with no calls. How the natural errors were marked is in [the reading instructions](GRAMMAR-NATURAL-AUDIT.md).
