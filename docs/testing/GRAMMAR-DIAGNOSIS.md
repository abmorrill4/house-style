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

## Natural errors, the result that counts
The natural part has 4,463 blocks of real documentation and 573 errors, 7.0 per 1,000 words. Commit d930f4c3, scorer version 4,
labels version 2, intervals resampled by topic.

| Measure | Result |
|---|---|
| Errors fixed, offered | 60.5% [55, 66] |
| Errors fixed, Change All | 33.9% [29, 39] |
| Wrong changes per 1,000 words, offered | 4.3 [3.2, 5.5] |
| Wrong changes per 1,000 words, Change All | 2.7 [1.8, 3.8] |
| Edit precision, F0.5 | 48.8%, 50.8% |
| Worth showing, of corrections and rows | 39.1% |
| Shown in 40 blocks, rows among them | 8.2, 3.1 |
| Clean blocks left untouched, proposed and offered | 92.4%, 93.1% of 4,014 |

In the 29 whole topics (13,092 words) a run fixes 40 of 66 errors, 18 of them in Change All. It makes 25 wrong changes, 9 of them
in Change All, shows 45 rows, and leaves 14 or 15 topics with no wrong change. It makes 33 calls a topic. The median topic's calls add
up to 47 seconds when made one after another.

### Causes, by how many failures each explains
| Cause | A run |
|---|---|
| Wrong change: "a" or "the" put into clipped text ("Added new option") | 185 of 364 wrong changes, 183 of the 229 in Change All |
| Not in Change All: a right change held as a suggestion | 153 of 379 errors Change All leaves |
| Not fixed: Luna was asked and proposed nothing | 119 |
| Not fixed: no check pointed at it (Latin short forms, spacing, names in capitals, end marks) | 64 |
| Not fixed: a right answer lost afterwards, 15 of them stray commas and small words the runner puts back | 33 |
| Not fixed: Luna proposed another fix | 10 |

The first three need different work. A rule over clipped text removes the first at a cost of about 3 fixes a run. Held
changes need better evidence, not more recall. Silent errors need the model asked a narrower question.

### Two variants on the same key
Commit 863b5efe, three runs, each against the main variant and paired by block.

| Measure | Main | With `typed+clip` | Difference | Without `kinds` | Difference |
|---|---|---|---|---|---|
| Fixed, offered, % | 60.5 | 57.2 | -3.3 [-4.9, -1.9] | 59.9 | -0.6 [-2.3, 1.0] |
| Fixed, Change All, % | 33.9 | 31.3 | -2.6 [-4.0, -1.3] | 32.7 | -1.2 [-2.4, 0.1] |
| Wrong per 1,000 words | 4.4 | 2.0 | -2.5 [-2.8, -2.1] | 4.1 | -0.3 [-0.6, 0.0] |
| Wrong in Change All per 1,000 words | 2.8 | 0.7 | -2.1 [-2.4, -1.8] | 2.2 | -0.6 [-0.8, -0.4] |
| Clean blocks untouched, % | 93.1 | 96.9 | +3.8 [3.3, 4.4] | 93.8 | +0.7 [0.3, 1.2] |
| Worth showing, % | 39.0 | 49.8 | +10.8 [9.0, 12.6] | 39.4 | +0.3 [-1.2, 1.8] |

- **`typed+clip` confirms the first cause.** Refusing articles and subjects in clipped text halves the wrong changes.
- **It costs about 19 fixes a run,** more than the 3 the text itself calls for. Most are articles in full sentences inside a list item or cell
  ("POST requests on Targets endpoint are no longer accepted"). The rule reads the block, and the sentence decides.
- **The variant without `kinds` made changes the readers have not judged,** 45 harmful a run against 12, so its harm is less certain.

### By kind
| Kind | Errors | Offered, % | No check | Not proposed | Other fix | Lost, left out | Held |
|---|---|---|---|---|---|---|---|
| Missing article | 106 | 83 | 0 | 16.7 | 0.3 | 0.7 | 7.7 |
| Noun number | 43 | 68 | 0 | 12.3 | 1.3 | 0 | 7.3 |
| Wrong word | 40 | 50 | 0 | 17.0 | 0.3 | 2.7 | 19.7 |
| Extra word | 36 | 41 | 0 | 9.7 | 0.7 | 11.0 | 14.7 |
| Misspelling | 35 | 33 | 20.3 | 0 | 0 | 3.0 | 9.7 |
| Comma splice | 33 | 76 | 0 | 6.0 | 0 | 2.0 | 0.3 |
| Missing word | 31 | 69 | 0 | 8.3 | 0.3 | 1.0 | 20.3 |
| Spacing | 30 | 16 | 17.7 | 0 | 1.0 | 6.7 | 2.0 |
| Agreement | 29 | 95 | 0 | 1.0 | 0.3 | 0 | 1.3 |
| Verb form | 27 | 74 | 0 | 6.3 | 0.7 | 0 | 19.7 |
| End mark | 25 | 55 | 10.0 | 0 | 1.0 | 0.3 | 3.7 |
| Capital | 20 | 5 | 15.7 | 0 | 0.7 | 2.7 | 0 |
| Preposition | 19 | 63 | 0 | 5.3 | 0.7 | 1.0 | 10.7 |
| Apostrophe | 16 | 67 | 0 | 3.0 | 0.3 | 2.0 | 7.3 |
| Pronoun | 13 | 13 | 0 | 11.0 | 0.3 | 0 | 1.7 |
| Word form | 13 | 87 | 0 | 1.7 | 0 | 0 | 7.3 |
| Extra article | 12 | 42 | 0 | 5.7 | 1.3 | 0 | 4.3 |
| Parallelism | 12 | 44 | 0 | 6.0 | 0.7 | 0 | 4.3 |

Kinds with fewer than 10 errors are left out. A kind with fewer than about 40 can't be told from its neighbor in this table.

### How they differ from planted ones
- **The checks don't know them.** The no-AI checks alone fix 55% of planted errors and about 7% of natural ones.
- **Kinds the planter never made.** Wrong word, extra word, preposition, pronoun and parallelism are 120 of the 573.
- **The source matters more than the element.** Paragraphs, list items and cells are fixed at 60, 61 and 65%. Release notes hold 16
  errors per 1,000 words and the content system guide 12, against under 6 in the others, so a result leans on those two.
- **Clipped text is where good text is spoiled.** List items take 178 of the 364 wrong changes a run.

### How the key was made
Two readers marked every line without seeing any output or each other, agreed outright on 540 errors, and a third settled
386 lines. Then:
- **Articles.** The first key marked some articles as missing in clipped text and the scorer faulted putting others in. Two
  readers judged the register of all 492 such places blind and agreed on 479. An article is now missing only in a full
  sentence. That took out 30 errors and 104 optional marks.
- **Import errors.** The corpus import swaps real names for phrases, which made errors such as "the a web provider". 19 score
  neither way.
- **Text written for the corpus.** 153 blocks were taken out.
- **Unlisted changes.** Two blind readers gave the same verdict on 595 of 681. They found that many changes the rules called
  harmful were corrections the key had not listed.

These changes moved the offered share from 57.4 to 60.5% and wrong changes from 4.4 to 4.3 per 1,000 words on the same replies.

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
