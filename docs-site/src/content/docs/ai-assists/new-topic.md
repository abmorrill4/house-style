---
title: Draft a new topic
description: Turn notes, a transcript or documents into a release note, task, guide or overview, and check it before you create it.
sidebar:
  order: 6
---

::next-release[New Topic drafts a topic from your notes and files.]{version="0.3.24"}

Select **House Style > New Topic** to draft a topic from notes or files. A project must be open.

## Give it your material

1. Type or paste into **Paste your notes or a transcript**. You can also select **Add Files…** to add Word, Excel, PowerPoint, PDF, OpenDocument, Rich Text, web page, text or Markdown files. Not every AI provider can read PDF files. See [Models and cost](/docs/settings-and-privacy/models-and-cost/).
2. In **Write**, choose **Release Note**, **Task**, **Guide** or **Overview**.
3. In **Based on**, choose a template from Flare's template folders, a topic in your project, or **Blank topic**. House Style remembers your choice for each type.
4. To ask for something in particular, type it in **Anything else (optional)**.
5. Select **Draft**.

As with a new topic from a template in Flare, the new topic keeps the stylesheet, file settings, snippets and proxies of the topic you chose. Snippets and proxies inside other content aren't kept. The draft follows its headings and replaces its typed text. A link that leads outside the project is removed. With **Blank topic**, the new topic links to the stylesheet that most topics in the project use.

## Check the draft

**Things to check** lists what to look at before you create the topic.

- Names and numbers that aren't in your source. With a PDF file attached, these aren't checked, and each web address that isn't in your other material is listed for you to check.
- Links from the template that were removed because they lead outside the project or to a network path, and links to check. From one of Flare's templates, links to files your project doesn't have are removed too.
- Places the source doesn't cover. Each one reads **Add details here.** on its own line, step or table cell. When part of a paragraph, step or cell needed the missing fact, all of it is left out, and the item shows its full text.
- A title that needs a fact the source doesn't give. You type the title, and **Create Topic** is unavailable until you do.
- Style issues the draft still has. They also show in the House Style Issues pane.
- The project variables the draft uses. A value that two variables share stays as text.
- The parts of your source that the draft left out, in case one of them belongs in the topic.

In the topic, each **Add details here.** has an annotation that says what was left out. The annotation isn't published, but the words **Add details here.** are, so replace each one before you build. To find them in all your topics, use **Analysis > More Reports > Files With Annotations** in Flare.

Select an item to see it. To ask for changes, type them in **Change the draft** and select **Draft Again**. The changes apply to the draft you're reading. What you typed in **Title** or **File name** stays until you draft from different material.

## Create the topic

Enter the **Title**, **File name** and **Folder**, then select **Create Topic**. The topic is added to the project and opens in the XML Editor. House Style never replaces a file that's already there. The topic isn't added to a TOC.

To remove the new topic, select **Undo** in the notice that appears. After you change the topic, delete it in Content Explorer instead.

## What it costs

The window shows the likely cost before you draft, and what the draft cost after. It tells you before you draft when your material is too long for the AI model. When the first draft has style issues or a part with a fact missing, the AI drafts it once more, so the cost can be higher than the estimate. See [Models and cost](/docs/settings-and-privacy/models-and-cost/).
