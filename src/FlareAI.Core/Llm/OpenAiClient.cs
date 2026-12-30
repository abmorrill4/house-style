using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Llm
{
    /// <summary>
    /// POST {baseUrl}/chat/completions, the shape OpenAI, Azure OpenAI, Mistral, xAI and most servers share. What differs
    /// between them (key header, output ceiling field, effort values, PDF part) comes from providers.json.
    /// </summary>
    public sealed class OpenAiClient : ILlmClient
    {
        private readonly ProviderDef _def;
        private readonly string _baseUrl;
        private readonly string _key;
        private readonly string _model;
        private readonly int _timeoutMs;

        public OpenAiClient(ProviderDef def, string baseUrl, string key, string model, int timeoutSeconds)
        {
            if (string.IsNullOrEmpty(key) && !def.KeyOptional) throw new LlmException("No API key configured. Open House Style > Settings.", 0, null, LlmFailure.Auth);
            _def = def;
            _baseUrl = LlmClientFactory.ResolveBaseUrl(def, baseUrl);
            _key = key;
            _model = model;
            _timeoutMs = Math.Max(10, timeoutSeconds) * 1000;
            LlmHttp.Prepare();
        }

        /// <summary>
        /// The same for every task. OpenAI puts the name and the schema ahead of the system prompt, so review, rewrite and
        /// restructure, which share a schema, share a cache entry only when the name matches too.
        /// </summary>
        private const string SchemaName = "answer";

        public static string BuildBody(ProviderDef def, string model, LlmRequest req)
        {
            return Body(def, string.IsNullOrEmpty(req.Model) ? model : req.Model, req).ToString(Formatting.None);
        }

        /// <summary>The body for exactly this model, whatever the request names. Shared with the gateway client.</summary>
        internal static JObject Body(ProviderDef def, string model, LlmRequest req)
        {
            var messages = new JArray();
            var system = PromptCache.System(req);
            var breakpoints = Providers.CacheBreakpoints(def, model);
            if (system.Count > 0)
                messages.Add(new JObject
                {
                    ["role"] = "system",
                    ["content"] = breakpoints ? new JArray(system.Select(TextPart).ToArray()) : (JToken)string.Join("\n\n", system.Select(p => p.Text).ToArray())
                });
            foreach (var turn in PromptCache.History(req, true))
                messages.Add(new JObject { ["role"] = turn.Role, ["content"] = breakpoints && turn.Keep != null ? new JArray(TextPart(turn)) : (JToken)turn.Text });
            messages.Add(new JObject { ["role"] = "user", ["content"] = UserContent(def, req) });

            var body = new JObject
            {
                ["model"] = model,
                ["messages"] = messages,
                [string.IsNullOrEmpty(def.MaxTokensField) ? "max_tokens" : def.MaxTokensField] = req.MaxTokens > 0 ? req.MaxTokens : AnthropicClient.DefaultMaxTokens,
                ["stream"] = false
            };
            var effort = Providers.Effort(def, model, req.Effort);
            if (effort != null) body["reasoning_effort"] = effort;
            if (req.Temperature != null) body["temperature"] = req.Temperature.Value;
            if (req.Schema != null)
                body["response_format"] = new JObject
                {
                    ["type"] = "json_schema",
                    ["json_schema"] = new JObject { ["name"] = SchemaName, ["strict"] = true, ["schema"] = req.Schema }
                };
            if (def.CacheKey && !string.IsNullOrEmpty(req.System) && req.CacheTtl != "none")
                body["prompt_cache_key"] = "hs-" + RequestKey.Hash(req.System);
            // Without this, OpenAI also writes an entry up to the end of the request, which is different every time and billed at 1.25x.
            if (breakpoints) body["prompt_cache_options"] = new JObject { ["mode"] = "explicit" };
            return body;
        }

        /// <summary>One text part, with a breakpoint where <see cref="PromptCache"/> puts one. OpenAI has one lifetime here, 30 minutes, so none is named.</summary>
        private static JObject TextPart(PromptCache.Part part)
        {
            var o = new JObject { ["type"] = "text", ["text"] = part.Text };
            if (part.Keep != null) o["prompt_cache_breakpoint"] = new JObject { ["mode"] = "explicit" };
            return o;
        }

        private static JToken UserContent(ProviderDef def, LlmRequest req)
        {
            var documents = req.Documents ?? new List<LlmImage>();
            var images = req.Images ?? new List<LlmImage>();
            if (documents.Count == 0 && images.Count == 0) return req.User ?? "";
            if (documents.Count > 0 && !def.TakesPdf) throw LlmErrors.NoPdf(def.Name);
            var parts = new JArray();
            foreach (var doc in documents)
            {
                var data = "data:" + doc.MediaType + ";base64," + doc.Base64;
                parts.Add(def.Pdf == "document_url"
                    ? new JObject { ["type"] = "document_url", ["document_url"] = data }
                    : new JObject { ["type"] = "file", ["file"] = new JObject { ["filename"] = "notes.pdf", ["file_data"] = data } });
            }
            foreach (var img in images)
                parts.Add(new JObject { ["type"] = "image_url", ["image_url"] = new JObject { ["url"] = "data:" + img.MediaType + ";base64," + img.Base64 } });
            parts.Add(new JObject { ["type"] = "text", ["text"] = req.User ?? "" });
            return parts;
        }

        public string Wire(LlmRequest request) { return _def.Route(_baseUrl) + "\n" + BuildBody(_def, _model, request); }

        public LlmResponse Complete(LlmRequest request)
        {
            var payload = Encoding.UTF8.GetBytes(BuildBody(_def, _model, request));
            var result = LlmHttp.Post(_baseUrl + "/chat/completions", payload, Math.Max(_timeoutMs, request.TimeoutSeconds * 1000), _baseUrl, _key, false, _def.Name, http =>
            {
                if (string.IsNullOrEmpty(_key)) return;
                if (_def.Auth == "api-key") http.Headers["api-key"] = _key;
                else http.Headers["Authorization"] = "Bearer " + _key;
            }, json => { LlmErrors.ThrowIfErrorReply(json, false, _key, _def.Name); return Parse(json); }, request.Cancel);
            result.Provider = _def.Id;
            return AnthropicClient.Check(result, request);
        }

        /// <summary>Reads a chat completion. Exposed for tests, and shared with the gateway client.</summary>
        public static LlmResponse Parse(string json)
        {
            var o = JObject.Parse(json);
            var choices = o["choices"] as JArray;
            if (choices == null || choices.Count == 0) throw new JsonSerializationException("no choices");
            var choice = choices[0];
            var msg = choice["message"] as JObject ?? new JObject();

            // A plain string, or a list of parts (reasoning models put their thinking in parts of its own).
            var text = new StringBuilder();
            var content = msg["content"];
            if (content is JArray)
            {
                foreach (var part in (JArray)content)
                    if ((string)part["type"] == "text") text.Append((string)part["text"]);
            }
            else if (content != null && content.Type == JTokenType.String) text.Append((string)content);

            var reason = (string)choice["finish_reason"];
            if (reason == "length" || reason == "model_length") reason = "max_tokens";
            if (reason == "content_filter" || !string.IsNullOrEmpty((string)msg["refusal"])) reason = "refusal";
            if (reason == "error") throw new LlmException("The AI couldn't finish its answer. Try again.", 0, null, LlmFailure.Contract);

            var usage = o["usage"] as JObject;
            var details = usage != null ? usage["prompt_tokens_details"] as JObject : null;
            var read = details != null ? (int?)details["cached_read_tokens"] ?? (int?)details["cached_tokens"] ?? 0 : 0;
            var write = details != null ? (int?)details["cached_write_tokens"] ?? (int?)details["cache_write_tokens"] ?? 0 : 0;
            var byTtl = details != null ? details["cached_write_token_details"] as JObject : null;
            return new LlmResponse
            {
                Text = text.ToString(),
                Model = (string)o["model"],
                StopReason = reason,
                // prompt_tokens includes the cache reads and writes; InputTokens is the uncached part, as the direct client reports it.
                InputTokens = usage != null ? Math.Max(0, ((int?)usage["prompt_tokens"] ?? 0) - read - write) : 0,
                OutputTokens = usage != null ? (int?)usage["completion_tokens"] ?? 0 : 0,
                CacheReadTokens = read,
                CacheWriteTokens = write,
                CacheWrite1hTokens = byTtl != null ? (int?)byTtl["cached_write_tokens_1h"] ?? 0 : 0
            };
        }
    }
}
