---
title: Rewrite text
description: Simplify, shorten or reword paragraphs, with every change tracked.
sidebar:
  order: 1
---

Select the paragraphs to rewrite, and then select **House Style > Rewrite**. To give an instruction, such as shorten to two sentences, use [Ask AI](/docs/ai-assists/ask-ai/) instead.

Rewrite needs the XML Editor. If the topic is open in the Text Editor, switch to the XML Editor first. If it's open in the Internal Text Editor, close it there and open it in the XML Editor.

::next-release[Rewrite asks you to switch to the XML Editor when your topic is open as text.]{version="0.3.23"}

The arrow next to **Rewrite**, and the right-click **Rewrite** item, list **Simplify** and **Shorten**. Each one runs without an instruction. A team can change their wording in the `FlareAI/prompts` folder of the team style guide, in `preset-simplify.md` and `preset-shorten.md`.

The AI changes only the wording. It can't change variables, cross-references, snippets, conditions, or formatting, and it doesn't write variables into its results. House Style refuses a rewrite that would. The result arrives as word-level tracked changes in one undo step. Press Ctrl+Z to take all of it out.

Before it applies anything, House Style checks the AI's result against the style rules. If the rewrite still breaks a rule, the AI gets one more try, with the remaining problems listed.

## Check the change

The result window shows removed words struck through and added words underlined. Select **Change** to apply it, or **Cancel** to leave the topic as it is. To see the change as markup, check **Show the markup**.

## When the structure must change

Some edits need a new structure, such as splitting one step into two or turning a paragraph into a list. To ask for one, select **House Style > Ask AI**, choose **Make a change**, and describe the new structure. When the AI says the change needs it, the result window offers **Restructure Instead…**. Restructuring isn't on the **Rewrite** menu.

House Style checks the new structure before it applies anything. Links, images, variables, cross-references, snippets, styles and conditions must come back as they were. If they don't, the AI gets one more try. If they still don't, House Style refuses the result and nothing changes.

House Style can reword a paragraph that has pending tracked changes, but it can't restructure it. Accept or reject those changes first.

## What it costs

Rewrite uses your AI key. See [Models and cost](/docs/settings-and-privacy/models-and-cost/).
