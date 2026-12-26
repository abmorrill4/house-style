---
title: Privacy
description: What stays on your computer, what is sent when you use AI, and what a report holds.
sidebar:
  order: 3
---

Style checks run on your computer. Lint Topic with rules only, and Lint Project, use no AI.

## When you use AI

When you use an AI feature, the text being checked and the rules that apply go to Anthropic under your key, or to your company's AI gateway. For alt text, the image goes too. With **No AI** chosen, nothing is sent.

Your key is encrypted for your Windows account and never written to a log.

## Saved AI reviews

::next-release[reusing saved reviews when you lint again, and Clear Saved AI Reviews]{version="0.3.23"}

House Style keeps AI reviews on your computer. When you lint again, a section you haven't changed uses its saved review and isn't sent for a new one. Editing text sends its section again, and a short topic is sent whole. **Rewrite** and **Ask** send your text every time you use them. A saved review holds the AI issues, with the words they flag, the suggested changes and the reason for each issue, which can quote a few words of your topic. It also holds the words the style rules would replace. It does not hold the rest of your topic. To delete them, open **House Style > Settings > Advanced** and select **Clear Saved AI Reviews**.

## Reports

House Style sends a report only when you choose **Send**, or by itself when **Send error reports automatically** is checked in Settings. Reports never include your topic text unless you type it in. They never include your key or any setting that could hold a secret. Select **Show Details** to see exactly what a report holds before it goes.

## Updates

::next-release[the check of a team guide kept in Git]{version="0.3.23"}

Once a day House Style asks GitHub for the latest release. The request carries no text, key or identifier.

If your team style guide is kept in Git, House Style also asks the guide's Git server whether there is a newer version. It does this when Flare starts, when you change Settings and when you lint. It sends none of your text, and signs in with the sign-in Git has already saved.

## Videos

Videos in this guide load nothing from YouTube until you select play. After you select play, the video plays in YouTube's privacy-enhanced mode, and [YouTube's privacy policy](https://policies.google.com/privacy) covers what YouTube collects.

For the full privacy statement, see the [Privacy page](/privacy.html).
