using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Llm
{
    /// <summary>
    /// POST {baseUrl}/models/{model}:generateContent. Gemini's OpenAI-compatible endpoint documents no PDF input, which
    /// Import Rules needs, so House Style calls the native API.
    /// </summary>
    public sealed class GeminiClient : ILlmClient
    {
        private static readonly string[] Refused = { "SAFETY", "RECITATION", "BLOCKLIST", "PROHIBITED_CONTENT", "SPII", "IMAGE_SAFETY", "IMAGE_PROHIBITED_CONTENT", "IMAGE_RECITATION" };

        private readonly ProviderDef _def;
        private readonly string _baseUrl;
        private readonly string _key;
        private readonly string _model;
        private readonly int _timeoutMs;

        public GeminiClient(ProviderDef def, string baseUrl, string key, string model, int timeoutSeconds)
        {
            if (string.IsNullOrEmpty(key)) throw new LlmException("No API key configured. Open House Style > Settings.", 0, null, LlmFailure.Auth);
            _def = def;
            _baseUrl = LlmClientFactory.ResolveBaseUrl(def, baseUrl);
            _key = key;
            _model = model;
            _timeoutMs = Math.Max(10, timeoutSeconds) * 1000;
            LlmHttp.Prepare();
        }

        public static string BuildBody(ProviderDef def, string model, LlmRequest req)
        {
            model = string.IsNullOrEmpty(req.Model) ? model : req.Model;
            var contents = new JArray();
            foreach (var turn in req.History ?? new List<LlmTurn>())
                contents.Add(Content(turn.Role == "assistant" ? "model" : "user", new JObject { ["text"] = turn.Text ?? "" }));

            var parts = new List<JObject>();
            foreach (var file in (req.Documents ?? new List<LlmImage>()).Concat(req.Images ?? new List<LlmImage>()))
                parts.Add(new JObject { ["inlineData"] = new JObject { ["mimeType"] = file.MediaType, ["data"] = file.Base64 } });
            parts.Add(new JObject { ["text"] = req.User ?? "" });
            contents.Add(Content("user", parts.ToArray()));

            var body = new JObject { ["contents"] = contents };
            var system = new[] { req.System, req.SystemPacks, req.SystemTerms }.Where(s => !string.IsNullOrEmpty(s)).ToArray();
            if (system.Length > 0)
                body["systemInstruction"] = new JObject { ["parts"] = new JArray(system.Select(s => (object)new JObject { ["text"] = s }).ToArray()) };

            var config = new JObject { ["maxOutputTokens"] = req.MaxTokens > 0 ? req.MaxTokens : AnthropicClient.DefaultMaxTokens };
            var effort = Providers.Effort(def, model, req.Effort);
            if (effort != null) config["thinkingConfig"] = new JObject { ["thinkingLevel"] = effort.ToUpperInvariant() };
            if (req.Schema != null)
                config["responseFormat"] = new JObject { ["text"] = new JObject { ["mimeType"] = "APPLICATION_JSON", ["schema"] = req.Schema } };
            body["generationConfig"] = config;
            return body.ToString(Formatting.None);
        }

        private static JObject Content(string role, params JObject[] parts)
        {
            return new JObject { ["role"] = role, ["parts"] = new JArray(parts.Cast<object>().ToArray()) };
        }

        /// <summary>The body the saved-review key is made from: the model is in the address, so it is added here.</summary>
        public static string WireBody(ProviderDef def, string model, LlmRequest req)
        {
            var body = JObject.Parse(BuildBody(def, model, req));
            body["model"] = string.IsNullOrEmpty(req.Model) ? model : req.Model;
            return body.ToString(Formatting.None);
        }

        public string Wire(LlmRequest request) { return _def.Id + "\n" + WireBody(_def, _model, request); }

        public LlmResponse Complete(LlmRequest request)
        {
            var model = string.IsNullOrEmpty(request.Model) ? _model : request.Model;
            var payload = Encoding.UTF8.GetBytes(BuildBody(_def, _model, request));
            var url = _baseUrl + "/models/" + Uri.EscapeDataString(model ?? "") + ":generateContent";
            var result = LlmHttp.Post(url, payload, Math.Max(_timeoutMs, request.TimeoutSeconds * 1000), _baseUrl, _key, false, _def.Name, http => http.Headers["x-goog-api-key"] = _key, Parse, request.Cancel);
            result.Provider = _def.Id;
            return AnthropicClient.Check(result, request);
        }

        /// <summary>Exposed for tests.</summary>
        public static LlmResponse Parse(string json)
        {
            var o = JObject.Parse(json);
            var candidates = o["candidates"] as JArray;
            var blocked = o["promptFeedback"] != null && o["promptFeedback"]["blockReason"] != null;
            if ((candidates == null || candidates.Count == 0) && !blocked) throw new JsonSerializationException("no candidates");
            var first = candidates != null && candidates.Count > 0 ? candidates[0] : new JObject();

            var text = new StringBuilder();
            var parts = first["content"] == null ? null : first["content"]["parts"] as JArray;
            if (parts != null)
                foreach (var part in parts)
                    if ((bool?)part["thought"] != true) text.Append((string)part["text"]);

            var reason = (string)first["finishReason"];
            if (blocked || Refused.Contains(reason)) reason = "refusal";
            else if (reason == "MAX_TOKENS") reason = "max_tokens";
            else if (reason != null && reason != "STOP") throw new LlmException("The AI couldn't finish its answer. Try again.", 0, null, LlmFailure.Contract);

            var usage = o["usageMetadata"] as JObject ?? new JObject();
            var read = (int?)usage["cachedContentTokenCount"] ?? 0;
            return new LlmResponse
            {
                Text = text.ToString(),
                Model = (string)o["modelVersion"],
                StopReason = reason,
                InputTokens = Math.Max(0, ((int?)usage["promptTokenCount"] ?? 0) - read),
                // Thinking is billed as output.
                OutputTokens = ((int?)usage["candidatesTokenCount"] ?? 0) + ((int?)usage["thoughtsTokenCount"] ?? 0),
                CacheReadTokens = read
            };
        }
    }
}
