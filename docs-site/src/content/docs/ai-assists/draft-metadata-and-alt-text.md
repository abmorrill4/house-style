---
title: Draft metadata and alt text
description: Draft a meta description, keywords and other metadata, and alt text for images.
sidebar:
  order: 6
---

Topic Metadata needs the XML Editor. If the topic is open in the Text Editor or the Internal Text Editor, switch to the XML Editor first.

::next-release[Topic Metadata leaves out text that has a condition.]{version="0.3.26"}

Select **House Style > Topic Metadata** to draft these for the open topic.

- a meta description and index keywords,
- search synonyms,
- micro content, which pairs questions with short answers, and glossary terms.

## Add the description to the topic

You see the current description and the draft, with a character count. Variables count as their values, and the draft uses them where your topic does. The window shows a variable by its name, such as `[General.ProductName]`. A description over 155 characters says how far over it is, and you can still add it. House Style also reads the text of snippets from your project. It leaves out text that has a condition.

1. Edit the draft.
2. Select **Add to Topic**. When the topic already has a description, the button is **Change**, and the new one replaces the old one. When a topic has several descriptions for different conditions, House Style changes one of them and keeps the rest.
3. Save the topic. The description then shows in the topic's **Properties**, on the **Meta Tags** tab.

House Style doesn't save the topic for you. The change isn't a tracked change, so it isn't listed on Flare's **Review** tab. To return to the old description, select **Put Back** before you close the window, or press Ctrl+Z in the editor.

## Copy the other drafts

The other drafts have a **Copy** button. House Style doesn't write them into the topic. You paste what you keep.

For images without alt text, use **Add Alt Text…** in the issues pane. Alt text also goes in only from the XML Editor. The AI looks at the image and the text around it, and drafts one sentence of 125 characters or fewer. You edit it before it's applied.
