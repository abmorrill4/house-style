---
title: Change a setting
description: What is on each tab of Settings.
sidebar:
  order: 1
---

Select **House Style > Settings**. To go through setup again, select **Run setup again…**.

![The AI tab of Settings, with the three ways to use AI, the Provider list, an empty API key box and the three models.](../../../assets/screenshots/settings-ai.png)

![The Style guide tab of Settings, with the team style guide list, New Style Guide, the project option and the team feedback folder.](../../../assets/screenshots/settings-style-guide.png)

| Tab | What's on it |
|---|---|
| AI | How House Style uses AI, your provider and its key, **Test connection**, and the models (see [Models and cost](/docs/settings-and-privacy/models-and-cost/)). |
| Style guide | Your team's style guide folder. A change to the ribbon applies the next time you start Flare. Leave the folder empty to use Google's guide plus your own changes, or select **New Style Guide…** to start a team guide. Also choose whether to use the open project's variables, glossary and StyleGuide folder, and set the team feedback folder. With a team style guide, your requests to your style guide owners go to that folder too, and the status under it says so. |
| Linting | Linting while you type, when you save, and when a build starts, and the markers in the editor. See [Work in the editor](/docs/check-your-writing/work-in-the-editor/). Also which fixes Fix Grammar shows, what its **Change All** changes, whether House Style learns from your choices and whether it tells you when a kind of fix is no longer shown. See [Rewrite text](/docs/ai-assists/rewrite-text/). |
| Advanced | Timeout, the diagnostics log, **Log in more detail (for support)**, **Send error reports automatically**, Markdown export after each HTML build, automatic updates, and the **Export for LLMs…**, **Diagnostics…**, **[Send Diagnostics…](/docs/troubleshooting/send-diagnostics/)**, **Clear Saved AI Reviews**, **Start the Tour Again** and **Report a Problem…** buttons. |

::next-release[The Linting tab has choices for Fix Grammar.]{version="0.3.25"}

You set your AI key in Settings and nowhere else. House Style stores it encrypted for your Windows account and never shows it again. The box stays empty and says a key is stored. Leave it empty to keep the key, or select **Remove the stored key**. A key set outside Settings, such as in a Windows variable, is not used.

House Style sends a report only when you choose **Send**, or by itself when **Send error reports automatically** is checked. Reports never include your topic text unless you type it in.
