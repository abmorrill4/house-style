---
title: What House Style does
description: What House Style checks, what it costs, and where its rules come from.
sidebar:
  order: 1
---

House Style adds a **House Style** tab to MadCap Flare Desktop. It lints your topics against a style guide and lists the issues it finds. You change or ignore each one.

Flare marks each change as a tracked change, so you can accept it, reject it, or undo it with Ctrl+Z, like an edit from a colleague.

## Three kinds of checks

| Check | What it finds | Cost |
|---|---|---|
| Style rules | Words to avoid, spellings, product names and other rules from the style guide's tables. Each comes with an exact fix. | Free |
| Structure | Images without alt text, skipped heading levels, tables without a header row, vague link text, and phone numbers, email addresses and URLs typed instead of a variable. | Free |
| AI review | What a table can't express, such as passive voice, wordiness or unclear steps. Each issue names the rule it applies. | From less than 1 cent to about 14 cents per topic, by model and length |

Style rules and structure checks run on your computer. The AI review is optional. You can use House Style with no AI at all.

## Where the rules come from

::next-release[Your own rules and changes now apply on top of your team's guide.]{version="0.3.23"}

The rules come from these sources. A later source wins over an earlier one. An exception made for one project still wins in that project.

1. **Google** is the Google developer documentation style guide, which is built in.
2. **Starter rules** come with House Style and are used when you don't have a team guide or can't reach it.
3. **Your team's style guide**, shown by its name.
4. **This project** holds the open project's variables, its glossary and its own rules.
5. **My style guide** holds your own rules and changes.

To see every rule, select **House Style > Rules**. See [Browse and change style rules](/docs/check-your-writing/browse-and-change-rules/).
