# Using a Bifrost gateway

House Style can send its AI requests through a [Bifrost](https://docs.getbifrost.ai) gateway instead of a direct
API key. Style checks always run inside the plugin; the gateway carries only the AI calls. Writers call the key a
**gateway key**; Bifrost calls it a virtual key.

## Writer setup
In first-run setup, or **House Style > Settings** on the **AI** tab:
- Choose **My company's AI service (gateway)**.
- **Base URL:** the gateway address, for example `https://bifrost.example.com`. House Style removes spaces, a trailing
  slash and a trailing `/v1`, and changes `http://` to `https://` (except for a gateway on the same computer).
- **Gateway key:** the virtual key. It's sent as `x-bf-vk` and stored with Windows DPAPI.
- Select **Test connection**.

The three model boxes take any model the gateway offers, in Bifrost's `provider/model` form, for example
`openai/gpt-6-luna`. A box left on Default uses a model the key allows. House Style reads the list with
`GET /v1/models`, and takes `openai/gpt-6-luna`, else `anthropic/claude-haiku-5-5`, else the listed model with the lowest
output price in `providers.json`, else the first one listed. If the gateway can't give a list within 15 seconds, it asks for
`openai/gpt-6-luna`. If the gateway refuses the default, the same request goes to the next model in that order. A team sets the models for everyone in the guide's `FlareAI/models.json`.

## Gateway key checklist
Before you give a writer a gateway key:
- The writer pastes the **whole** key (`sk-bf-...`), with no spaces or line breaks.
- The virtual key allows the models chosen in the three boxes, and each of their providers. For boxes on Default, one allowed model is enough.
- Bifrost v1.5 and later treat empty allow-lists as deny all: set `allowed_models` on the virtual key's provider config,
  `key_ids: ["*"]`, and `models` on each provider key (see the example below).
- Set an **expiry** and a **budget** on the key. For budget sizes, see `docs/testing/ai-cost.md`.
- Check it with **Test connection** in the plugin, or with the Bench `--gateway` command below.

## Gateway admin
Create a virtual key that allows the models writers will use, with a budget. The example allows the default model. Writers' computers must reach the gateway address.
Nothing else is needed: no MCP server or tool configuration.

Bifrost v1.5 and later treat empty allow-lists as *deny all*, so list the models on the provider key and give
the virtual key `key_ids: ["*"]`. Otherwise every request fails with `no keys found for provider: openai`. Verified
with `maximhq/bifrost:v2.3.2`:

```json
{
  "client": { "enforce_auth_on_inference": true },
  "providers": { "openai": { "keys": [
    { "name": "openai-key-1", "value": "env.OPENAI_API_KEY", "weight": 1.0,
      "models": ["gpt-6-luna"] } ] } },
  "governance": { "virtual_keys": [
    { "id": "vk-flare", "name": "flare", "value": "sk-bf-<secret>", "is_active": true,
      "provider_configs": [ { "provider": "openai", "weight": 1.0, "key_ids": ["*"],
        "allowed_models": ["gpt-6-luna"] } ] } ] }
}
```

To check a gateway without Flare: `set BIFROST_VK=<key>` then
`tools\FlareAI.Bench\bin\Debug\net48\FlareAI.Bench.exe --gateway <url> --sample 4 --rewrites 2` (runs real reviews and
rewrites through it).

## How it talks to the gateway
`BifrostClient`: `POST {gateway}/v1/chat/completions`, OpenAI-compatible body, `stream: false`, structured outputs via
`response_format: json_schema`, images as `image_url` data URIs, PDFs as `file` parts. The model is sent as
`provider/model`; a bare `claude-*` name gets `anthropic/`. Claude models get Anthropic cache markers and
GPT models get OpenAI's, on the same parts of the prompt (`PromptCache`). Every model gets its provider's effort values, output limit field and PDF support from `providers.json`, which also prices them. The prompts and response contract are the same as
Anthropic direct, and every edit still passes `XhtmlValidator` before it touches the topic.
