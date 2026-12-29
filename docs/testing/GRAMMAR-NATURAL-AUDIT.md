# Finding the errors real documentation holds

You are writing the answer key of a grammar test. The lines are blocks of real published technical documentation in US English. Nobody
planted anything. You will see no program's output, and must not look for any. Open only the files named to you.

Each line is `id<TAB>element: text`. The text is XHTML inner markup of a paragraph (`p`), list item (`li`), table cell (`td`, `th`),
heading (`h1` to `h4`) or definition (`dd`). A `<MadCap:variable name="..."/>` stands for a name, such as a product.

Read every line in order, as a careful copy editor who has to be right. Mark:

1. **Real errors**: what a careful reader would call a mistake, not a preference. Write each as `[[kind|typed|fix~other fix]]`, where `typed` is
   the text exactly as it stands (empty for something missing) and each fix is a full replacement for it. List every correction a good
   editor would accept with the meaning kept (both "a" and "the" where both work). Take in neighboring words when the fix needs them.
   Keep the mark as short as the fix allows.
   Kinds: a-an agreement apostrophe capital comma-splice confusable doubled-word end-mark extra-article extra-word fragment misspelling
   missing-article missing-word noun-number parallelism preposition pronoun run-on spacing tense verb-form word-form wrong-word
2. **Matters of taste** that some editors would change and others not: `[[optional|typed|other]]`, and `[[comma||,]]` for a comma that could
   be added. Mark only likely ones.

These are not errors: the clipped style of labels, table cells, list items and headings ("Present if realm is present", "Added a field"), a
missing period at the end of a cell, heading, label or list item, lowercase product and command names, unusual technical terms, and dull
or clumsy wording. When you hesitate between error and taste, it is taste. A missing period at the end of a full paragraph of whole
sentences is an error, but not after a line that leads in to a list or ends with a link or code.

An article (a, an, the) is missing only in a full sentence, one with its own subject and verb or an instruction to the reader. In clipped text (a
heading, label, cell phrase, list fragment, or changelog entry that opens with a bare verb such as "Added" or "Fixed an issue where") putting one in is
taste, so don't mark it at all.

With each mark replaced by its `typed` part the line must be character for character what it was. A mark may hold markup only as whole
elements, the same on both sides. `|`, `~`, `[[` and `]]` can't be inside a mark's texts. Marks never nest. If a line is too broken to have
an answer key, write `{"id": "...", "drop": true}`.

Write one JSON object a line, only for lines you mark: `{"id": "...", "text": "..."}` with the full marked text, without the `element: `
prefix, in UTF-8 with LF line ends. Expect very roughly 5 to 20 real errors in 100 lines. Read. Don't grep for patterns or write a script that decides.
