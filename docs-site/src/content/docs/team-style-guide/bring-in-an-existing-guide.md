---
title: Bring in an existing guide
description: Turn a style guide or term list you already have into rules, by filling in a template or with your own AI.
sidebar:
  order: 3
---

::next-release[Import Rules loads a rules file without AI.]{version="0.3.23"}

This topic is for style guide owners. You can bring a style guide or term list you already have into House Style as a rules file. A rules file loads without AI, so you don't need a key, and it works with AI turned off.

There are two ways to make one. You can fill in the template yourself, or ask your own AI to do it from your guide.

Writers who aren't owners can open Import Rules from **My Requests**. For them, the checked rules go to the owners as requests.

## Fill in the template

1. Select **House Style > Import Rules**.
2. Select **Save a Template…**, and save the workbook.
3. Open the workbook in Excel and add one rule to each row of the **Rules** sheet. The **Instructions** sheet explains each column. Replace the example rows or leave them, because House Style skips them.
4. Save the workbook.
5. In Import Rules, select **Add notes or an old guide…**, select **Add Files…**, and pick the workbook.
6. Select **Extract rules**.

## Use your own AI

Any AI that can read an attached file can do this, on any plan.

1. Select **House Style > Import Rules**.
2. Select **Copy the Prompt**.
3. Paste the prompt into your AI and attach your style guide. You don't need to attach the template.
4. Copy the code block in the reply with its **Copy** button.
5. In Import Rules, select **Add notes or an old guide…**, paste it into the box, and select **Extract rules**.

You can also save the reply as a Markdown or CSV file and add it with **Add Files…**. Read each rule before you keep it, because an AI can get a rule wrong or add one that your guide doesn't have. Compare it with the sentence under **From your notes**.

If your guide is long, your AI may stop partway and say that more rows follow. Ask it to continue, and paste each code block in turn.

## Columns in a rules file

A rules file is an Excel workbook (.xlsx), a CSV file or a Markdown table with these columns. Capitals and spaces in the column names don't matter, and names such as **Avoid**, **Use** and **Why** work too.

| Column | What to put in it |
|---|---|
| **Type** | Word, Term, Guideline or Pattern. |
| **Don't write** | The words or phrases to avoid, separated by commas. For a term, the wrong spellings. For a pattern, a regular expression. |
| **Write instead** | The word to use, or the term as you want it written. Type *(delete)* to remove the words. Leave it empty to only point them out. |
| **Guideline** | The guideline as one sentence. |
| **Level** | Error, Warning or Suggestion. The default is Warning. |
| **Reason** | Why the rule exists. |
| **Bad example** | A sentence that breaks the rule. |
| **Good example** | The same sentence written correctly. |
| **Source sentence** | Where the rule comes from in your old guide. |

| Type | What it does | Checked by |
|---|---|---|
| Word | Uses one word or phrase instead of another. | Lint |
| Term | Writes a name or term one way. | Lint |
| Guideline | Gives advice that takes judgment, with examples. | AI review |
| Pattern | Finds text that follows a pattern. | Lint |

Each rule keeps its level, reason and examples. When a word you don't want is part of the words you do want, it becomes a Term rule, so text that already reads right isn't flagged.

A word you write with a capital is flagged only with that capital, so type ordinary words in small letters. A one-word name with a capital inside it, such as *GitHub*, is also flagged in its other capitals. List every other wrong spelling in **Don't write**.

## Rows that are skipped

After the file loads, House Style lists the rows you should check, with the row or line number. Every row of your file is either in the list of rules or named there with why it wasn't imported.

- A row is left out when your own rules already cover it, or when Google's rules or the starter rules give the same replacement for the same words.
- A row that gives a different replacement from Google's or the starter rules' stays in the list, unchecked, with their suggestion under **Evidence**. If you add it, your rule is used instead.
- Two rows that disagree both stay in the list, unchecked. Check the one you want.
- A Word or Term row that is only symbols, such as *&*, stays unchecked, because it's flagged even inside other text.
- When a file ends partway through a row, that row is left out and the rows before it load.
- A pattern that doesn't match its bad example, or that matches its good example, stays unchecked.
- A row is left out when it has a problem, such as a missing word, a spreadsheet formula, HTML tags or a pattern that doesn't work.
- A column that House Style doesn't know isn't read.

One file can hold up to 2,000 rules and be up to 10 MB.

## Review and add the rules

The rules appear under **From your rules file** in the list, the same as rules from your notes. Change or remove any of them, check the ones to keep, and select **Add checked rules to the guide**. See [Import rules](/docs/team-style-guide/import-rules/) for the rest.

## The prompt

This is the text that **Copy the Prompt** copies.

```text
Convert the attached style guide into a table of style rules for House Style, a style checker for MadCap Flare.

Reply with one Markdown table inside a code block, and nothing else. Use exactly these columns, in this order:

| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |

What goes in each column

- Type is Word, Term, Guideline or Pattern.
  - Word means a word or phrase to replace with another, or to avoid.
  - Term means a name or term that has one correct spelling or capitalization.
  - Guideline means advice that takes judgment and can't be checked by matching words.
  - Pattern means text that only a regular expression can find.
- Don't write holds the words or phrases to avoid, separated by commas. For a Term, it holds the wrong spellings. For a Pattern, it holds the regular expression. For a Guideline, leave it empty.
- Write instead holds the replacement, or the correct term. Write (delete) when the words should be removed. Leave it empty when there is no single replacement. For a Guideline, leave it empty.
- Guideline holds the advice as one short sentence that starts with a verb. Fill it in only when Type is Guideline.
- Level is Error, Warning or Suggestion. Use Error when the style guide says must or never, Suggestion when it says consider or prefer, and Warning for everything else.
- Reason says why, in 12 words or fewer. Leave it empty if the style guide gives no reason.
- Bad example is one short sentence that breaks the rule. For a Word, Term or Pattern row, it must contain the text the row looks for.
- Good example is the same sentence written correctly.
- Source sentence is the sentence from the style guide that the rule comes from, copied exactly.

How to choose

- Put one rule in each row. Put each word swap in its own row.
- Give every name in a product or term table its own Term row.
- Word and Term rows match whole words. Put only the words themselves in Don't write, with no quotation marks. For punctuation, symbols, spacing and abbreviations that end with a period, use a Pattern or a Guideline.
- A Word or Term row is used everywhere. If the guide allows the word in some places, or bans it only as a verb or in one sense, use a Guideline.
- A Term row can't catch a lowercase term written with a capital first letter, such as "Work order" for work order. Use a Guideline for that.
- If two statements in the guide disagree, keep both rows.
- Prefer Word and Term, because House Style checks them without AI. Use Guideline only when matching words would flag correct text.
- A word that is right in some senses, such as "once", "since", "here" or "above", belongs in a Guideline row.
- Use Pattern only when Word and Term can't express the rule. Write a space in a pattern as \s, never as a typed space. Inside a pattern, write | as \|. Check that the pattern matches the bad example and doesn't match the good example.
- Include every rule that the style guide states. Don't invent rules, and don't add general writing advice of your own.
- The guide's history, its contacts and its approval process aren't writing rules, so they need no row.

How to format the table

- Write one row per line, with no line breaks inside a cell.
- Write a pipe character inside a cell as \|.
- Don't put HTML, links or bold text in a cell.
- If the guide is long, read all of it before you answer. If you can't fit every rule in one reply, stop at the end of a row and say that more rows follow.
```
