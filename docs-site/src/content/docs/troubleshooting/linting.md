---
title: Fix linting and editing problems
description: Lint finds nothing, the issues pane is gone, or House Style refuses a change.
sidebar:
  order: 4
---

## Lint finds nothing

- Check the line at the top of the pane. **No issues match these filters** means a filter is hiding them. Select **Clear Filters**.
- To see issues you or your team set aside, select **Ignored Issues** or **Exemptions**. Both are at the bottom of the pane after Lint Topic. After Lint Project, **Ignored Issues** is at the top.
- After Lint Project, check **Excluded Files** and **Show Skipped Rules** at the top of the pane.
- Text inside a block quotation or an inline quote isn't checked for wording.
- With text selected, Lint Topic lints only the paragraphs that contain it.
- With AI off, only the style rules run.
- If the pane says your team's style guide couldn't be read, see [Fix team style guide problems](/docs/troubleshooting/team-guide/).

## The issues pane is gone

Select **House Style > Reopen Issues**. It brings back your last results without linting again.

## Buttons or issues are hidden in a short pane

::next-release[a list that keeps three issues in view in a short pane]{version="0.3.23"}

Drag the pane taller, or scroll. In a short pane, the buttons and filters scroll to make room for the list.

## A disabled rule still shows

Changes to rules apply from your next lint, so lint again. If you sent a request to disable the rule, it stays on until an owner approves it. See [Ask for a rule change](/docs/team-style-guide/ask-for-a-rule-change/).

## "Open a project first"

::next-release[linting with no topic open]{version="0.3.23"}

Open the Flare project, and then select **Lint Project** again.

## "Open a topic in the XML Editor first"

Open a topic in the XML Editor, and then try again.

## "Switch to the XML Editor"

::next-release[the request to switch to the XML Editor when your topic is open as text]{version="0.3.23"}

**Change**, **Change All**, **Go To**, **Rewrite**, **Ask AI** changes, **Topic Metadata** and **Write an Introduction** don't work on a topic that's open as text. Switch from the Text Editor to the XML Editor. If the message says to close the file in the Internal Text Editor, close it there and open it in the XML Editor.

## "Couldn't read your unsaved changes"

::next-release[linting your unsaved changes]{version="0.3.23"}

House Style linted the saved file instead. This can happen when the markup in the Text Editor is unfinished. Finish the markup, or save the file, and lint again.

## House Style refused a change

House Style refuses any AI result that would drop or change a variable, cross-reference, snippet or condition. Nothing in the topic changes. Try a narrower instruction or make the change yourself, and [report it](/docs/troubleshooting/#report-a-problem).

## A paragraph with a variable can't be restructured

House Style won't split such a paragraph or make it a list, because Flare can't redo (Ctrl+Y) that kind of change. The result window says why, and nothing changes. Wording edits and word fixes work. Make the structural change yourself.

## A list can't become a table

House Style won't turn one kind of block into another, such as a list into a table or a paragraph into a list, because Flare can't make that change as a tracked change. Make that change yourself, or ask for an edit that keeps the first block, such as an intro paragraph followed by a list.
