---
title: Ask AI
description: Ask a question about your text, or tell the AI what to change or write.
sidebar:
  order: 2
---

Select the text you want to talk about, and then select **House Style > Ask AI**. With nothing selected, your question or instruction applies only to the paragraph or other block your cursor is in. In a list or table, that is the item or row. To include the whole topic, select all of it.

Choose one of these, type your question or instruction, and then select **Run**.

| Choice | What it does |
|---|---|
| **Ask a question** | Answers a question about the text. It changes nothing. |
| **Make a change** | Changes the text the way you describe. |
| **Insert at the cursor** | Writes new text where your cursor is. You can choose it only when no text is selected. See [Write new text at the cursor](/docs/ai-assists/write-new-text/). |
| **Have a conversation** | Lets you ask, refine and then apply. See [Ask AI as a conversation](/docs/ai-assists/ask-ai-conversation/). |

Making a change, inserting text and having a conversation need the XML Editor. If the topic is open in the Text Editor, switch to the XML Editor first. If it's open in the Internal Text Editor, close it there and open it in the XML Editor. You can also ask a question from the Text Editor, but not from the Internal Text Editor.

::next-release[You can ask about a topic that's open in the Text Editor, and House Style reads what you typed there.]{version="0.3.23"}

## Ask a question

The answer opens in its own window. Read it, and then select **Close**.

## Make a change

The result window shows removed words struck through and added words underlined. To see the change as markup, check **Show the markup**. Select **Change** to apply it as a tracked change, or **Cancel** to leave the topic as it is.

![The Ask AI result window with Show the markup checked, showing the suggested paragraph as markup and the Change button.](../../../assets/screenshots/ask-ai-result.png)

Some edits need a new structure, such as splitting one step into two or turning a paragraph into a list. See [When the structure must change](/docs/ai-assists/rewrite-text/#when-the-structure-must-change).

## What it costs

Ask AI uses your AI key. See [Models and cost](/docs/settings-and-privacy/models-and-cost/).
