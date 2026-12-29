---
title: Privacy
description: What stays on your computer, what is sent when you use AI, and what a report holds.
sidebar:
  order: 3
---

Style checks run on your computer. Lint Topic with rules only, and Lint Project, use no AI.

## When you use AI

When you use an AI feature, the text being checked and the rules that apply go to the provider you choose on the AI tab of Settings, under your key, or to your company's AI gateway. House Style sends them nowhere else for AI. For alt text, the image goes too, for Import Rules, the files you add, and for New Topic, the text you paste, the files you add and the headings of the topic you base it on. House Style also asks a gateway which models your key allows, and that request holds none of your text. With **No AI** chosen, nothing is sent.

The provider can be Anthropic, OpenAI, Google Gemini, Azure OpenAI, Amazon Bedrock, Mistral, xAI, or a server whose address you enter. A service such as OpenRouter passes your text on to the company that runs the model. A server on your computer keeps it there unless that server sends it on. How your text is stored and used is set by your provider's terms.

Each key is encrypted for your Windows account, sent only to its own provider, and never written to a log. A key stays saved for each provider you have used, so you can switch back. Choosing **No AI** removes them all. If you change the Base URL to another server, you need to enter a key for it.

## Saved AI reviews

House Style keeps AI reviews on your computer. When you lint again, a section you haven't changed uses its saved review and isn't sent for a new one. Editing text sends its section again, and a short topic is sent whole. **Rewrite** and **Ask** send your text every time you use them. A saved review holds the AI issues, with the words they flag, the suggested changes and the reason for each issue, which can quote a few words of your topic. It also holds the words the style rules would replace. It does not hold the rest of your topic. To delete them, open **House Style > Settings > Advanced** and select **Clear Saved AI Reviews**.

::next-release[House Style reuses saved AI reviews, and you can delete them.]{version="0.3.23"}

## Reports

House Style sends a report only when you choose **Send**, or by itself when **Send error reports automatically** is checked in Settings. Reports never include your topic text unless you type it in. They never include your key or any setting that could hold a secret. Select **Show Details** to see exactly what a report holds before it goes.

## Updates

Once a day House Style asks GitHub for the latest release. The request carries no text, key or identifier.

If your team style guide is kept in Git, House Style also asks the guide's Git server whether there is a newer version. It does this when Flare starts, when you change Settings and when you lint. It sends none of your text, and signs in with the sign-in Git has already saved.

## Videos

Videos in this guide load nothing from YouTube until you select play. After you select play, the video plays in YouTube's privacy-enhanced mode, and [YouTube's privacy policy](https://policies.google.com/privacy) covers what YouTube collects.

For the full privacy statement, see the [Privacy page](/privacy.html).
