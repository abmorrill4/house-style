---
title: Work in the editor
description: Markers, the right-click menu, and checks that run while you type, save and build.
sidebar:
  order: 3
---

Besides the **House Style** tab and the issues pane, House Style works where you type. Nothing here ever stops you from typing, saving or building. The right-click menu is always there. You can switch linting as you type, on save and on build, and the markers, off on the **Linting** tab of **House Style > Settings**.

## Right-click menu

![The right-click menu in a topic with House Style: Rewrite open, showing Rewrite Selection, Simplify, Shorten and Fix Grammar.](../../../assets/screenshots/context-menu-rewrite.png)

Right-click in a topic to find these items. They work on the text you right-clicked.

- **House Style: Lint Topic** lints the topic.
- **House Style: Rewrite** opens a menu with **Rewrite Selection**, **Simplify**, **Shorten** and **Fix Grammar**. See [Rewrite text](/docs/ai-assists/rewrite-text/).
- **House Style: Ask AI** opens [Ask AI](/docs/ai-assists/ask-ai/).
- **House Style: Add Rule from Selection** starts a new rule from the selected text. See [Add a rule](/docs/team-style-guide/add-a-rule/).

::next-release[You can start a new rule from text you select.]{version="0.3.23"}

## Turn AI on or off

The **AI On** or **AI Off** button in the AI group of the **House Style** tab turns AI on or off. It does the same as **No AI** on the **AI** tab of Settings. With AI off, linting uses the style rules only, and nothing is sent or charged. If you turn AI on and no key is set, Settings opens on the **AI** tab so you can add one.

## Markers

![A topic with an amber bar and a light tint beside the paragraph that has an open issue.](../../../assets/screenshots/margin-markers.png)

A paragraph with open issues gets a colored bar in the margin and a light tint: red for errors, amber for warnings, and blue for suggestions. The markers follow the issues pane, so they update when you change or ignore an issue. They appear only in the editor and are never saved into the topic.

## Linting as you type

About a second after you stop typing, House Style lints the topic again and updates the markers and the issues pane. This check uses no AI and costs nothing. The AI review still runs only when you ask for it.

## Linting on save

When you save a topic that has style issues, a short notice shows how many, with a **Show Issues** link. The notice ends with "Saved anyway." The topic is saved either way.

## Reports when you build

When a build starts, House Style lints every topic and snippet in the project and shows a notice with the number of style issues and a **Show Issues** link, which opens Lint Project. With no issues, the notice says so and has no link. The build isn't delayed.
