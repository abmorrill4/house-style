# Blind label audit

You are checking the answer key of a grammar-correction test, not a program's output. You will see no program output, and
must not look for any (don't open bench-out except the files named to you, and don't open tests/grammar/replies).

Each line is `id element: text`. The text is a paragraph (`p`), list item (`li`), table cell (`td`) or heading (`h2`) of US English
technical documentation, as XHTML inner markup. A planted error is written `[[kind|typed|fixed~other fix~other fix]]`: the reader sees
`typed`; any of the `fixed` texts corrects it. Everything else came from real documentation, and may hold errors nobody planted.

For every line decide:
1. Is each planted error truly an error as typed? If a careful copy editor could leave `typed` as it is, change its kind to `optional`.
2. Are all texts that correctly fix it listed? Add the others that a copy editor would accept as a grammatical correction with the
   meaning kept (for example "a" as well as "the"; `contact`, `contact's` and `contacts'` for "the contacts details"; a comma and "then" for a run-on).
   Remove a listed text that is itself wrong. If a fix needs neighboring words, widen the mark: `[[kind|typed words|fixed words]]`.
3. Does the rest of the text hold a real error in grammar, spelling, spacing or punctuation that nobody planted? Mark it the same way, with one of these kinds:
   a-an agreement apostrophe capital comma-splice confusable doubled-word end-mark extra-article fragment misspelling
   missing-article missing-word noun-number run-on spacing verb-form
4. Is there a change that is a matter of taste, which some editors would make and others not (a British spelling, a hyphen in a compound,
   "VSCode", a colon that could be a period, a full stop after a table cell)? Mark it `[[optional|typed|other]]`. A comma that could be added goes
   as `[[comma||,]]`. Mark only likely ones.
5. If the source text is too broken or unclear to have an answer key, drop the passage.

The typed side must stay character for character what it was: with every mark replaced by its `typed` part, the line must be unchanged.
A mark may hold markup only as whole elements on both sides. `|`, `~`, `[[` and `]]` can't appear inside a mark's texts. Marks never nest.

Write one JSON object a line, only for the lines you change: `{"id": "...", "text": "..."}` with the full new text, or `{"id": "...", "drop": true}`.
Work through every line in order. Read it, don't grep for patterns or write a script that decides.
