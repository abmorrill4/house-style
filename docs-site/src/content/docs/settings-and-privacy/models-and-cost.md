---
title: Models and cost
description: Which AI model does which task, what it costs, and how a team sets models.
sidebar:
  order: 2
---

Style checks, structure checks and Lint Project use no AI and cost nothing. AI costs money only when you use an AI feature: the AI review in Lint Topic, Rewrite, Ask AI (a question, a change, new text at the cursor, or a conversation), Write an Introduction, New Topic, Rewrite… on an issue, Topic Metadata, Add Alt Text, and the AI steps in Import Rules, Rule Decisions and Test Rules.

## Choose a provider

A new install starts with OpenAI and its gpt-6-luna model.

::next-release[OpenAI and gpt-6-luna are the default.]{version="0.3.25"}

With **My own API key**, choose your provider on the AI tab of Settings or in setup, then enter the key for it. Each provider keeps its own key and models, so you can switch back without typing them again. You pay the provider you choose.

| Provider | Fast | Standard | Deep | PDF files in Import Rules |
|---|---|---|---|---|
| Anthropic | Claude Haiku 5.5 | Claude Haiku 5.5 | Claude Haiku 5.5 | Yes |
| OpenAI | gpt-6-luna | gpt-6-luna | gpt-6-luna | Yes |
| Google Gemini | gemini-3.5-flash-lite | gemini-helium | gemini-4-carbon | Yes |
| Amazon Bedrock | Claude Haiku 5.5 | Claude Haiku 5.5 | Claude Haiku 5.5 | Yes |
| Mistral | mistral-small-2603 | mistral-large-4-0 | mistral-large-4-0 | Yes |
| xAI | grok-4.3 | grok-4.7 | grok-4.7 | No |
| Azure OpenAI | Your deployment names | Your deployment names | Your deployment names | No |
| Custom (OpenAI-compatible) | Your model names | Your model names | Your model names | No |

- For **Azure OpenAI**, enter your resource address as the **Base URL**, and your deployment name as the standard model.
- For **Amazon Bedrock**, use an Amazon Bedrock API key, and change the region in the **Base URL** if yours isn't us-east-1. Bedrock runs the Claude models.
- **Custom (OpenAI-compatible)** is for OpenRouter, Ollama, LM Studio and other servers that accept OpenAI-style requests. Enter the address and a model name. A server on your computer usually needs no key. The address must use https unless the server is on your computer. Not every model can give House Style the answer format it needs. If a feature reports an unexpected format, try another model.

## Choose models on a gateway

With **My company's AI service (gateway)**, you can use any model your gateway offers. In the three model boxes on the AI tab of Settings or in setup, type the name as your gateway lists it, with the provider first, such as `openai/gpt-6-luna`.

A box you leave on **Default** uses a model that your gateway key allows. It is gpt-6-luna if the key allows it, and Claude Haiku 5.5 if not. If the key allows neither, House Style picks another model from the gateway's list. The box shows the name of the model. Select **Refresh** on the AI tab to read the list again.

## Which model does what

The tiers are the same for every provider. Effort is how long the model thinks before it answers.

| Task | Tier | Effort |
|---|---|---|
| AI review, Rewrite, Ask AI, Insert at the cursor, Write an Introduction, New Topic, conversations | Standard | Medium |
| Alt text, rules from notes | Standard | Medium |
| Rewrite… on an issue, Topic Metadata | Fast | Medium |
| Draft a change with AI (owners) | Deep | High |

Leave the models on **Default** unless your style guide owner says otherwise.

If you added an Anthropic key before version 0.3.25, your standard model is still Claude Sonnet 5.5. To use Claude Haiku 5.5 instead, choose **Default** for the standard model on the AI tab of Settings.

## What it costs

The cost depends on the model and the length of the topic. These are the costs of one AI review:

| Topic | gpt-6-luna | Claude Sonnet 5.5 |
|---|---|---|
| Under 300 words | Less than 1 cent | About 3 cents |
| 300 to 800 words | Less than 1 cent | About 9 cents |
| 800 to 2,000 words | About 1 cent | About 14 cents |

With gpt-6-luna, a writer who checks about 17 topics a week spends about $1 a month. A rewrite, an answer from Ask AI, an introduction, alt text or a topic's description and keywords costs less than 1 cent, and so does a new topic. Import Rules costs about 2 cents for a style guide of 1,500 words. The Claude costs were measured in October 2026, and the gpt-6-luna costs in December 2026.

**Lint Topic** and **Lint Again** reuse the saved review of each section you haven't changed, at no cost. Editing text reviews its section again, and a short topic is reviewed whole. Editing the topic title reviews the whole topic again. **Review Again with AI** pays for a new review. With gpt-6-luna and the Claude models, AI reviews you run close together cost less, with your own key or through a gateway.

The footer of the House Style Issues pane shows the estimated cost of this session's AI calls, from each provider's list prices. When House Style doesn't know a model's price, as with Azure OpenAI, Amazon Bedrock, custom servers and model names it doesn't list, it shows the number of tokens used instead. Check your provider's bill for what you pay.

**Diagnostics…** in **House Style > Settings > Advanced** shows the models in use and, for this session, the AI calls and estimated cost per task.

## Set models for the team

A style guide owner can set models for every writer in the guide's `FlareAI/models.json`. The team file wins over each writer's Settings. The model names in it apply to writers who use Anthropic or the gateway. A name with the provider first, such as `openai/gpt-6-luna`, applies only to writers who use the gateway. With another provider, writers keep their own models, and the rest of the file still applies.

```
{
  "tiers": { "fast": { "model": "claude-haiku-5-5", "effort": "medium" } },
  "tasks": { "review": "standard" },
  "review_unit": "section"
}
```

- `review_unit`: `section` (the default) reviews a short topic, or one heading's worth of a long one, at a time. `block` reviews one paragraph, list item or table row at a time. Sections cost less and run faster.
- `always_packs`: the groups of rules every review includes. The default is Headings, UI, Lists and Steps. Other groups, such as the Code rules, are sent only for sections that need them.
