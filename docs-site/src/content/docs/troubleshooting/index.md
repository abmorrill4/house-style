---
title: Troubleshoot
description: Find a fix for your problem, or report it.
sidebar:
  order: 1
---

Start with the page that matches your problem.

- [Fix install and update problems](/docs/troubleshooting/install-and-updates/). Setup stops with an error, the **House Style** tab is missing, or updates don't arrive.
- [Fix AI problems](/docs/troubleshooting/ai/). The key is rejected, the gateway can't be reached, or the AI review is off.
- [Fix linting and editing problems](/docs/troubleshooting/linting/). Lint finds nothing, the issues pane is gone, or a change is refused.
- [Fix team style guide problems](/docs/troubleshooting/team-guide/). The team guide can't be read, has changed, or a request isn't sent.
- [Send diagnostics](/docs/troubleshooting/send-diagnostics/). Support asks you for your log files.

## An issue is wrong

Right-click the issue in the pane and select **Report False Positive…**, and then pick a reason. The rule, the flagged words and your reason are sent. For an issue about extra spaces, a short description such as (two spaces) is sent in place of words. The surrounding sentence is sent only if you check **Include the surrounding sentence**. The issue stays in the list, so you can still Ignore it.

## Report a problem

Select **Help > Report a Problem…**, describe the problem or the change you'd like, and select **Send**. **Include diagnostic details** adds your House Style and Flare versions, your Windows version, your settings without keys or folder paths, and the end of `%APPDATA%\FlareAI\diag.log`. The log has timings and errors, never your topic text or your key. A report never includes your topic text unless you type it in.

When House Style hits an error, **House Style ran into a problem** opens. Add what you were doing if you like, and select **Send** or **Don't Send**. **Show Details** shows exactly what is sent. To send error reports without being asked, check **Send error reports automatically**, here or in **Settings > Advanced**.

If House Style can't send the report, it saves it as a zip file in **Documents\House Style Reports** and tells you where. Attach the file to a new issue on GitHub or to an email. Select **Open GitHub Issues** or **Email Report**, depending on how your IT department set it up, or **Open Folder** to find the file. **Send** becomes **Try Again**.

## See what House Style is doing

**Diagnostics…** in **House Style > Settings > Advanced** shows your version, whether updates are on, what House Style takes as the selection, and the AI use of this session.
