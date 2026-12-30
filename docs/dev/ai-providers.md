# AI providers

What each provider's API takes and returns, and what House Style does with it. Checked against the providers' own
pages on 2026-12-25, and caching for OpenAI and Azure on 2026-12-29. "Read" means the page was read. "Snippet" means only a search result was seen. "Not checked" means
it was not confirmed and House Style either avoids it or a real run has to confirm it.

The definitions (addresses, key header, default models, prices, effort values, PDF support) are in
`src/FlareAI.Core/providers.json`. Update that file and this note together.

## Which client serves which provider

| Provider | Client | Request | PDF | Price known |
|---|---|---|---|---|
| Anthropic | `AnthropicClient` | `POST /v1/messages` | yes | yes |
| Company gateway | `BifrostClient` | `POST /v1/chat/completions` | by model | models in `providers.json` |
| Amazon Bedrock | `AnthropicClient` | `POST /anthropic/v1/messages` | yes | no |
| Google Gemini | `GeminiClient` | `POST /models/{model}:generateContent` | yes | yes |
| OpenAI | `OpenAiClient` | `POST /chat/completions` | yes | yes |
| Azure OpenAI | `OpenAiClient` | `POST /openai/v1/chat/completions` | not sent | no |
| Mistral | `OpenAiClient` | `POST /chat/completions` | yes | yes |
| xAI | `OpenAiClient` | `POST /chat/completions` | no | yes |
| Custom | `OpenAiClient` | `POST /chat/completions` | not sent | no |

Gemini has a native client because its OpenAI-compatible endpoint documents no PDF input, which Import Rules needs, and
no cached-token field.

Common to all: history is sent as alternating user and assistant turns, the key only in a header, redirects are not
followed, and TLS 1.2 is switched on. The answer is checked the same way for every provider (cut off, refused, not the
asked-for JSON) before anything reaches the document.

Effort: the value asked for is sent if the model lists it, else the nearest lower one it lists, else its lowest. A model
with no list (Azure names that aren't OpenAI model names, custom servers, typed names) gets no effort field.

## Default models

Every tier has one default per provider, in `providers.json`. A new install starts on OpenAI with `gpt-6-luna`
(`Providers.Preferred`). Anthropic and Bedrock default to Haiku 5.5. On a gateway the default is `GatewayDefault`, which reads
the allowed models from `GET /v1/models` once per address and key while Flare is open and picks Luna, then Haiku, then the listed
model with the lowest output price. A request says `LlmRequest.DefaultModel` when nobody chose its model, so a model a writer or
a team's `models.json` names is always sent as named. If the gateway refuses the default, the same request goes to the
next model, once, from the list as it is then. The refused one isn't asked for again until Flare restarts or every model was
refused. A list that fails or takes more than 15 seconds is tried again only after the gateway has refused both Luna and Haiku.

Settings from version 0.3.24 and earlier hold `claude-sonnet-5-5` where nobody chose a model. On a gateway the box showed that
as Default, so it means Default (`PluginSettings.FromOlderVersion`). With an Anthropic key the box showed the name, so it stays.

## Prompt caching

`PromptCache` decides which parts of a request are kept, for every client that marks its own cache. The parts are the
instructions with the always-on rules, the rule packs, and earlier turns of a conversation. The word rules for the text come after
the last mark, because they differ for every topic. Each client writes the marks in its provider's form.

| Client | Mark | Lifetime |
|---|---|---|
| Anthropic, Bedrock, Claude models on a gateway | `cache_control` | 1 hour or 5 minutes (`Routing.CacheFor`) |
| GPT models at OpenAI, at Azure under OpenAI's model name, and on a gateway | `prompt_cache_breakpoint` on a text part, with `prompt_cache_options.mode` `explicit` | 30 minutes |
| Mistral, xAI | `prompt_cache_key` | The provider's |
| Gemini, custom servers, Azure deployments with a name of their own | None | The provider's |

The two OpenAI fields are sent only for a model marked `cacheBreakpoints` in `providers.json`, because Azure answers 400 to
them for older models and another server may do the same.

## Company gateway (Bifrost, read)

- The OpenAI-compatible route takes every provider, named `provider/model`. A bare name is resolved from Bifrost's model
  catalog (v1.5 and later) or refused. The `/openai` and `/anthropic` integration routes also take the prefix, so no
  second client is needed for non-Claude models.
- A bare `claude-*` name (as in a team's `models.json`) is sent with `anthropic/`.
- Request fields follow the provider in the name (`Providers.ThroughGateway`).
- `GET /v1/models` lists only the models the virtual key allows (tested 2026-12-29 with a key that allows four). A page can
  end with `next_page_token`. Without a key it answers 401.
- Bifrost passes `cache_control` and `prompt_cache_breakpoint` on unchanged (read, and tested with both).
  <https://docs.getbifrost.ai/api-reference/models/list-available-models>
- Real calls (2026-12-27, `openai/gpt-6-luna` through `BifrostClient` and its body): the reply names `gpt-6-luna`.
  Bifrost turns the request into a Responses call (`extra_fields.converted_request_type`). The top-level
  `reasoning_effort` arrives as `reasoning.effort` (a made-up value is refused naming that field), and
  `max_completion_tokens` caps the output.
- A Luna answer cut off at the ceiling comes back with an empty `choices` list and zero usage, not
  `finish_reason: length`, so House Style says the answer couldn't be read and can't price that call.
- A virtual key without the provider answers 403 `provider_blocked`.
- Sources: <https://docs.getbifrost.ai/integrations/openai-sdk/overview>,
  <https://docs.getbifrost.ai/integrations/anthropic-sdk/overview>,
  <https://docs.getbifrost.ai/quickstart/gateway/provider-configuration>,
  <https://docs.getbifrost.ai/providers/provider-routing>,
  <https://docs.getbifrost.ai/providers/supported-providers/openai>, <https://docs.getbifrost.ai/providers/reasoning>

## Anthropic

Unchanged. Models and prices (USD per million tokens, input / output / cache read): Haiku 5.5 0.10 / 0.50 / 0.01,
Sonnet 5.5 2 / 10 / 0.20, Opus 5.5 4 / 20 / 0.20. Writes are 1.25x input (5 minutes) or 2x (1 hour).

## OpenAI (read)

- Base `https://api.openai.com/v1`, `Authorization: Bearer`. Chat Completions is supported by the gpt-6 models.
- System prompt as a `system` message. Ceiling `max_completion_tokens`, which includes reasoning. `max_tokens` is deprecated.
- `reasoning_effort` none, minimal, low, medium, high, xhigh, max, by model. gpt-6.2-sol rejects none.
- `response_format` `json_schema` with `name`, `schema`, `strict`. Images as `image_url` data URLs. PDF as a `file`
  part with `filename` and `file_data` (data URL).
- Caching needs marks from GPT-5.6 on: `prompt_cache_breakpoint` `{"mode":"explicit"}` on a content part, at most four new ones a
  request, after at least 1,024 tokens. An entry lives 30 minutes. Without `prompt_cache_options` `{"mode":"explicit"}`
  OpenAI also writes an entry up to the end of the last message. Effort, schema and schema name come before the system message
  in the cached text, so a task shares an entry only when all three match (measured 2026-12-29). `usage.prompt_tokens_details.cached_tokens` and `cache_write_tokens`, both inside
  `prompt_tokens`. Reads cost 0.1x (less for sol and astra), writes 1.25x.
- Refusals in `message.refusal`. `finish_reason` stop, length, content_filter.
- Errors `error.{message,type,code}`: 401, 403, 404 `model_not_found`, 429 for rate limits and spent credit, 500, 503.
- Models and prices (input / output / cached): gpt-6-luna 0.10 / 0.50 / 0.01, gpt-6.1-terra 1 / 5 / 0.05,
  gpt-6.2-sol 2 / 10 / 0.10, gpt-6.3-astra 8 / 40 / 0.40. Long context (over 272k) costs more and is not counted.
- Sources: <https://developers.openai.com/api/docs/models>, <https://developers.openai.com/api/docs/pricing>,
  <https://developers.openai.com/api/reference/resources/chat/subresources/completions/methods/create/>,
  <https://developers.openai.com/api/docs/guides/prompt-caching>, <https://developers.openai.com/api/docs/guides/error-codes>

## Google Gemini (read)

- Base `https://generativelanguage.googleapis.com/v1beta`, header `x-goog-api-key`.
- `systemInstruction.parts`, `contents[]` with roles `user` and `model`, parts `text` or `inlineData` (images and PDF, up
  to 50 MB or 1,000 pages).
- `generationConfig.maxOutputTokens`, `thinkingConfig.thinkingLevel`, `responseFormat.text` with `mimeType`
  `APPLICATION_JSON` and a JSON Schema subset.
- Answer in `candidates[].content.parts[]` (thought parts skipped), `finishReason` STOP, MAX_TOKENS, SAFETY and others,
  `promptFeedback.blockReason`.
- Caching is implicit. `usageMetadata.cachedContentTokenCount` is inside `promptTokenCount`. Thinking
  (`thoughtsTokenCount`) is billed as output.
- Errors `error.{code,message,status,details}`. A bad key is 400 with reason `API_KEY_INVALID`. 402 and 429
  `RESOURCE_EXHAUSTED` for spent credit and rate limits.
- Models and prices: gemini-3.5-flash-lite 0.30 / 2.50 / 0.03, gemini-helium 1.50 / 7.50 / 0.075, gemini-4-hydrogen
  1.50 / 7.50 / 0.075, gemini-4-neon 3 / 15 / 0.15, gemini-4-carbon 4 / 20 / 0.20. Cache storage and, from
  2027-01-12, Gemini 4 cache writes are billed too and are not counted.
- Sources: <https://generativelanguage.googleapis.com/$discovery/rest?version=v1beta>,
  <https://aistudio.google.com/docs/generate-content/thinking>, <https://aistudio.google.com/docs/pricing>,
  <https://ai.google.dev/gemini-api/docs/structured-output?generate-content=true>,
  <https://ai.google.dev/gemini-api/docs/openai> (the compatible endpoint, `/v1beta/openai/`)

## Azure OpenAI and Azure AI Foundry (read)

- v1 API at `https://RESOURCE.openai.azure.com/openai/v1/` or `.services.ai.azure.com/openai/v1/`, header `api-key` (or an
  Entra bearer token, which House Style doesn't do). No `api-version`. `model` is the deployment name.
- Chat Completions takes the OpenAI fields. The cache breakpoint fields work on standard deployments of GPT-5.6 and later, and
  older models answer 400. A deployment name doesn't say which model it runs, so the fields are sent only when it is an OpenAI
  model name. <https://learn.microsoft.com/en-us/azure/foundry/openai/how-to/prompt-caching>
- Not checked: PDF input over Chat Completions, and prices. Import Rules refuses PDFs and costs show as tokens.
- Source: <https://learn.microsoft.com/en-us/azure/foundry/openai/api-version-lifecycle>

## Amazon Bedrock (read)

- A Bedrock API key works as a bearer token or `x-api-key`, so no AWS request signing is needed.
- Claude models take the Anthropic Messages shape at `https://bedrock-mantle.{region}.api.aws/anthropic/v1/messages`
  with `anthropic-version` 2023-06-01. Model ids `anthropic.claude-haiku-5-5`, `anthropic.claude-sonnet-5-5`,
  `anthropic.claude-opus-5-5`. Prompt caching and structured output work. The `fallbacks` parameter, the Files API and
  the models list do not, and House Style sends none of them to Bedrock.
- Other Bedrock models are reachable through Custom at `https://bedrock-runtime.{region}.amazonaws.com/openai/v1`.
- Not checked: the 1-hour cache lifetime on this endpoint (review and rewrite ask for it), and prices.
- Sources: <https://docs.aws.amazon.com/bedrock/latest/userguide/api-keys.html>,
  <https://docs.aws.amazon.com/bedrock/latest/userguide/inference-messages-api.html>,
  <https://docs.aws.amazon.com/bedrock/latest/userguide/inference-chat-completions.html>,
  <https://platform.claude.com/docs/en/build-with-claude/claude-in-amazon-bedrock>

## Mistral (read, prices partly snippet)

- Base `https://api.mistral.ai/v1`, bearer. `max_tokens`, `response_format` `json_schema`, `prompt_cache_key`.
- PDF as a `document_url` part with a data URL. Images as `image_url`.
- `usage.prompt_tokens_details.cached_tokens`. Cached input at 10% (snippet).
- `finish_reason` stop, length, model_length, error. Reasoning answers can be a list of chunks, of which only `text`
  chunks are read.
- `reasoning_effort`: mistral-large-4-0 low, medium, high. mistral-small-2603 only none and high, so none is sent.
- Models and prices: mistral-small-2603 0.15 / 0.60, mistral-large-4-0 0.70 / 2.10 / 0.07.
- Sources: <https://docs.mistral.ai/api/>, <https://docs.mistral.ai/inference/pricing>

## xAI (read)

- `docs.x.ai` now redirects to `docs.grok.com`, which gives the base as `https://api.grok.com/v1`. A real call has to
  confirm it, as older material says `api.x.ai`. Bearer.
- Chat Completions works but is marked legacy in favour of Responses. `max_completion_tokens` counts visible output.
- `reasoning_effort` low, medium, high, xhigh on grok-4.7; low and medium on grok-4.3 (House Style's list).
- `usage.prompt_tokens_details.cached_tokens`, `prompt_cache_key`. Images yes. Files only through Responses, so no PDF.
- Models and prices (under 200k): grok-4.3 1.25 / 2.50 / 0.20, grok-4.7 2 / 6 / 0.50.
- Sources: <https://docs.grok.com/docs/models>, <https://docs.grok.com/developers/pricing>

## OpenRouter, Ollama, LM Studio (read)

All go through Custom. No key is needed for a local server.

- OpenRouter: `https://openrouter.ai/api/v1`, bearer, `response_format`, `cached_tokens` and `cache_write_tokens`,
  errors `error.{code,message}`. <https://openrouter.ai/docs/api/reference/overview>
- Ollama: `http://localhost:11434/v1`, key ignored, `response_format`, `max_tokens`, base64 images.
  <https://docs.ollama.com/api/openai-compatibility>
- LM Studio: `http://localhost:1234/v1`, `max_tokens`. Not checked: its structured output page.
  <https://lmstudio.ai/docs/developer/openai-compat>

PDF is not sent through Custom because servers differ. Not every model follows a strict JSON schema. The answer is
checked, so a model that doesn't gives "didn't match the expected format" and nothing changes.

## Real check

Caching was checked with real calls through a Bifrost gateway on 2026-12-29, for gpt-6-luna and Claude Haiku 5.5. It has not
been tried with a key from OpenAI, Azure, Anthropic or any other provider directly.

The only real calls beyond Anthropic so far are through Custom (2026-12-25, real Flare): `openai/gpt-6-luna` behind a Bifrost
gateway answered Test connection, the AI review, Rewrite, a two-turn Ask AI and Add Alt Text, and a model the key lacks gave
the key-isn't-allowed message. No provider's own address has been called. To check, save a key for each provider in House Style's
Settings on a test machine, then:

```powershell
$env:HOUSESTYLE_PROVIDER_TEST_SETTINGS = "$env:APPDATA\FlareAI\settings.json"
dotnet test tests/FlareAI.Integration.Tests --filter "FullyQualifiedName~Live_EachProvider"
```

It costs a few cents. Each provider must answer Test connection and one structured request. Also confirm by hand:

- Lint Topic's AI review, Rewrite, Ask AI (two turns) and Add Alt Text give usable results at each default model.
- Import Rules reads a PDF with Anthropic, OpenAI, Gemini, Mistral and Bedrock.
- A second review within a few minutes reports cached tokens in Diagnostics.
- The strict schemas in `Actions/Contracts.cs` are accepted by OpenAI, Gemini, Mistral, xAI and Azure.
- The xAI address, the Bedrock model ids and 1-hour cache, and Azure deployment names work.
- A wrong key and a wrong model name give the expected message.
