---
name: measure-quality
description: Use before you tune, measure, compare or report how good a lint rule, a check or an AI feature is, including any accuracy, precision or recall number and any "A is better than B". Says which text to measure on, how to judge it blind and how to state a number.
---

# measure-quality: a number is only as good as how you got it

## Before the run
1. Write down the question and the result that would count as good enough.
2. Choose the set.

| Set | Use it for |
|---|---|
| Obvious cases | A gate that runs offline before anything else |
| Planted errors | Catching regressions only. They are far denser than real text, so their scores flatter |
| Real text at its real error density | The quality result |
| Text nobody has read or tuned on | A claim. Once you look at its items or tune on it, it is an ordinary set |

## Run and judge
1. Count undecided items as failures. That covers a missing recording, a skipped item and a swallowed error.
2. Judge blind. The judge must not know which version or product produced an answer.
3. Use two judges, from different vendors where you can, and add items with known answers to check them.
4. Price each guard. Count the right results it discards and the wrong ones it stops.
5. For grammar, compare against an outside checker such as Harper or LanguageTool, not only your own earlier numbers.
6. Run live models by hand only, and note what the run cost.

`docs/testing/BENCH.md` and `docs/testing/CORPUS.md` say how to run the corpus and what its labels mean.

## State a number
Every number carries all of these, every time you repeat it.

- The set, its size and its error density
- The interval (95%)
- What was tuned on that set
- What the run cost, when it called a model

For example, "40 of 42 sentences, 95%, interval 84% to 99%, hand-written, checks were tuned on it."

- Compare two versions on the same items. A lead such as 56 against 52 is noise. Say so.
- A target is met only when the low end of the interval meets it.
- When a result turns out wrong, correct it plainly in your next message.
