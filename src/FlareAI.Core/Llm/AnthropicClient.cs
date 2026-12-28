using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Llm
{
    /// <summary>
    /// POST {baseUrl}/v1/messages with x-api-key. Built on HttpWebRequest because the plugin must target .NET 4.0.
    /// Per request: model, effort and an output schema (structured outputs). The response is checked before it is
    /// read: an answer cut off at the ceiling or a safety refusal becomes a typed <see cref="LlmException"/>.
    /// Sonnet 5.5 / Opus 5.5 / Fable requests opt into server-side refusal fallbacks.
    /// </summary>
    public sealed class AnthropicClient : ILlmClient
    {
        public const string ApiVersion = "2023-06-01";
        public const string FallbackBeta = "server-side-fallback-2026-07-01";
        public const int DefaultMaxTokens = 16000;

        private readonly string _baseUrl;
        private readonly string _apiKey;
        private readonly string _model;
        private readonly int _timeoutMs;
        private readonly string _route = Providers.Anthropic;
        private readonly string _who;
        private readonly string _wireRoute = Providers.Anthropic;

        /// <summary>The same Messages API served by another provider (Amazon Bedrock).</summary>
        public AnthropicClient(string baseUrl, string apiKey, string model, int timeoutSeconds, ProviderDef provider)
            : this(baseUrl, apiKey, model, timeoutSeconds)
        {
            _route = provider.Id;
            _who = provider.Name;
            _wireRoute = provider.Route(baseUrl);
        }

        public AnthropicClient(string baseUrl, string apiKey, string model, int timeoutSeconds)
        {
            if (string.IsNullOrEmpty(apiKey)) throw new LlmException("No API key configured. Open House Style > Settings.");
            string url, err;
            if (!LlmErrors.TryNormalizeBaseUrl(string.IsNullOrEmpty((baseUrl ?? "").Trim()) ? "https://api.anthropic.com" : baseUrl, out url, out err)) throw new LlmException(err);
            _baseUrl = url;
            _apiKey = apiKey;
            _model = model;
            _timeoutMs = Math.Max(10, timeoutSeconds) * 1000;
            EnsureTls12();
        }

        /// <summary>Models that accept the server-side "default" refusal fallback (Claude API).</summary>
        public static bool UsesFallback(string model)
        {
            return model != null && (model.StartsWith("claude-sonnet-5-5") || model.StartsWith("claude-opus-5") || model.StartsWith("claude-fable-5"));
        }

        /// <summary>Exposed for tests: the exact JSON body we send.</summary>
        public static string BuildBody(string model, LlmRequest req)
        {
            model = string.IsNullOrEmpty(req.Model) ? model : req.Model;
            var body = new JObject
            {
                ["model"] = model,
                ["max_tokens"] = req.MaxTokens > 0 ? req.MaxTokens : DefaultMaxTokens,
                ["messages"] = Messages(req)
            };
            var system = SystemBlocks(req);
            if (system != null) body["system"] = system;
            if (req.Temperature != null) body["temperature"] = req.Temperature.Value;
            var output = new JObject();
            if (!string.IsNullOrEmpty(req.Effort)) output["effort"] = req.Effort;
            if (req.Schema != null) output["format"] = new JObject { ["type"] = "json_schema", ["schema"] = req.Schema };
            if (output.Count > 0) body["output_config"] = output;
            if (UsesFallback(model)) body["fallbacks"] = "default";
            return body.ToString(Formatting.None);
        }

        /// <summary>
        /// The system prompt as text blocks with their cache breakpoints, or null without one. The gateway client sends the same
        /// blocks, so what is cached and for how long is decided here and in <see cref="HistoryMessages"/> only.
        /// </summary>
        internal static JArray SystemBlocks(LlmRequest req)
        {
            if (string.IsNullOrEmpty(req.System)) return null;
            // The system prompt (instructions + the always-on rules) is identical across calls: cache it, so per-section
            // reviews and repeat checks pay for it once. The rule packs for the unit's content are a second cached block.
            // How long it lives is the task's choice (Routing.CacheFor): an hour for review and rewrite, which writers
            // use every few minutes all day (2x once, then 0.1x per read); five minutes or nothing for tasks used a few
            // times a week, where an hour-long write would rarely be read.
            var ttl = req.CacheTtl ?? "1h";
            var cached = ttl != "none";
            var block = new JObject { ["type"] = "text", ["text"] = req.System };
            if (cached) block["cache_control"] = ttl == "1h" ? new JObject { ["type"] = "ephemeral", ["ttl"] = "1h" } : new JObject { ["type"] = "ephemeral" };
            var system = new JArray(block);
            if (!string.IsNullOrEmpty(req.SystemPacks))
            {
                // Always 5 minutes: shared by the units of one check (a shorter TTL may follow a 1-hour one).
                var packs = new JObject { ["type"] = "text", ["text"] = req.SystemPacks };
                if (cached) packs["cache_control"] = new JObject { ["type"] = "ephemeral" };
                system.Add(packs);
            }
            if (!string.IsNullOrEmpty(req.SystemTerms))
                system.Add(new JObject { ["type"] = "text", ["text"] = req.SystemTerms });   // unique per text: caching it would only cost
            return system;
        }

        /// <summary>
        /// The earlier turns of a conversation. The last one carries a cache breakpoint (a 5-minute one, like the rule packs),
        /// so the next turn reads the conversation so far instead of paying for it again.
        /// </summary>
        internal static JArray HistoryMessages(LlmRequest req)
        {
            var messages = new JArray();
            var history = req.History ?? new List<LlmTurn>();
            for (var i = 0; i < history.Count; i++)
            {
                var text = history[i].Text ?? "";
                JToken content = text;
                if (i == history.Count - 1 && text.Length > 0 && (req.CacheTtl ?? "1h") != "none")
                    content = new JArray(new JObject { ["type"] = "text", ["text"] = text, ["cache_control"] = new JObject { ["type"] = "ephemeral" } });
                messages.Add(new JObject { ["role"] = history[i].Role, ["content"] = content });
            }
            return messages;
        }

        /// <summary>The history, then the new user message.</summary>
        private static JArray Messages(LlmRequest req)
        {
            var messages = HistoryMessages(req);
            messages.Add(new JObject { ["role"] = "user", ["content"] = UserContent(req) });
            return messages;
        }

        /// <summary>Plain text, or image blocks followed by the text when the request carries images.</summary>
        private static JToken UserContent(LlmRequest req)
        {
            if ((req.Images == null || req.Images.Count == 0) && (req.Documents == null || req.Documents.Count == 0)) return req.User ?? "";
            var parts = new JArray();
            if (req.Documents != null)
                foreach (var doc in req.Documents)
                    parts.Add(new JObject { ["type"] = "document", ["source"] = new JObject { ["type"] = "base64", ["media_type"] = doc.MediaType, ["data"] = doc.Base64 } });
            foreach (var img in req.Images ?? new List<LlmImage>())
                parts.Add(new JObject { ["type"] = "image", ["source"] = new JObject { ["type"] = "base64", ["media_type"] = img.MediaType, ["data"] = img.Base64 } });
            parts.Add(new JObject { ["type"] = "text", ["text"] = req.User ?? "" });
            return parts;
        }

        public string Wire(LlmRequest request) { return _wireRoute + "\n" + BuildBody(_model, request); }

        public LlmResponse Complete(LlmRequest request)
        {
            var model = string.IsNullOrEmpty(request.Model) ? _model : request.Model;
            var payload = Encoding.UTF8.GetBytes(BuildBody(_model, request));

            var http = (HttpWebRequest)WebRequest.Create(_baseUrl + "/v1/messages");
            http.Method = "POST";
            http.ContentType = "application/json";
            http.Accept = "application/json";
            http.Timeout = Math.Max(_timeoutMs, request.TimeoutSeconds * 1000);
            http.ReadWriteTimeout = http.Timeout;
            http.AllowAutoRedirect = false;
            http.UserAgent = "FlareAI/0.1 (MadCap Flare plugin)";
            FlareAI.Core.Update.LoopbackProxy.Apply(http);
            http.Headers["x-api-key"] = _apiKey;
            http.Headers["anthropic-version"] = ApiVersion;
            if (UsesFallback(model)) http.Headers["anthropic-beta"] = FallbackBeta;
            http.ContentLength = payload.Length;

            LlmResponse resp;
            var cancel = request.Cancel;
            cancel.ThrowIfCancellationRequested();
            using (cancel.Register(http.Abort))
            try
            {
                using (var s = http.GetRequestStream()) s.Write(payload, 0, payload.Length);
                using (var r = (HttpWebResponse)http.GetResponse())
                {
                    if ((int)r.StatusCode >= 300 && (int)r.StatusCode < 400) throw LlmErrors.FromRedirect((int)r.StatusCode);
                    resp = Parse(ReadAll(r));
                }
            }
            catch (Exception) when (cancel.IsCancellationRequested) { throw new OperationCanceledException(cancel); }
            catch (JsonException jex) { throw LlmErrors.FromMalformed(jex, false, _who); }
            catch (IOException ioex) { throw LlmErrors.FromDropped(ioex, false, _baseUrl, _who); }
            catch (WebException wex)
            {
                var r = wex.Response as HttpWebResponse;
                if (r == null) throw LlmErrors.FromNetwork(wex, false, _baseUrl, _who);
                var text = ReadAll(r);
                var detail = text;
                try { detail = JObject.Parse(text)["error"]["message"].ToString(); } catch (Exception) { }
                throw LlmErrors.FromHttp((int)r.StatusCode, detail, false, _apiKey, _who, r.Headers["Retry-After"]);
            }
            if (_route != Providers.Anthropic) resp.Provider = _route;
            return Check(resp, request);
        }

        /// <summary>
        /// Stop reason first, then the contract: a cut-off answer, a refusal, or JSON that doesn't parse never reaches
        /// a caller as if it were a result.
        /// </summary>
        public static LlmResponse Check(LlmResponse resp, LlmRequest request)
        {
            if (resp.StopReason == "max_tokens")
                throw new LlmException("The AI's answer was cut off (" + resp.OutputTokens + " tokens). Try a smaller selection.", 0, null, LlmFailure.Truncated);
            if (resp.StopReason == "refusal")
                throw new LlmException("The AI declined this request (safety filter). Try rewording or a smaller selection.", 0, null, LlmFailure.Refusal);
            if (request.Schema != null)
            {
                try { resp.Json = JObject.Parse(resp.Text); }
                catch (JsonException ex) { throw new LlmException("The AI's answer didn't match the expected format.", 0, ex, LlmFailure.Contract); }
            }
            return resp;
        }

        /// <summary>Exposed for tests.</summary>
        public static LlmResponse Parse(string json)
        {
            var o = JObject.Parse(json);
            var sb = new StringBuilder();
            var content = o["content"] as JArray;
            if (content != null)
                foreach (var block in content)
                    if ((string)block["type"] == "text") sb.Append((string)block["text"]);

            var usage = o["usage"] as JObject;
            return new LlmResponse
            {
                Text = sb.ToString(),
                Model = (string)o["model"],
                StopReason = (string)o["stop_reason"],
                InputTokens = usage != null ? (int?)usage["input_tokens"] ?? 0 : 0,
                OutputTokens = usage != null ? (int?)usage["output_tokens"] ?? 0 : 0,
                CacheReadTokens = usage != null ? (int?)usage["cache_read_input_tokens"] ?? 0 : 0,
                CacheWriteTokens = usage != null ? (int?)usage["cache_creation_input_tokens"] ?? 0 : 0,
                CacheWrite1hTokens = usage != null && usage["cache_creation"] is JObject cc ? (int?)cc["ephemeral_1h_input_tokens"] ?? 0 : 0
            };
        }

        private static string ReadAll(HttpWebResponse resp)
        {
            using (var s = resp.GetResponseStream())
            using (var r = new StreamReader(s, Encoding.UTF8))
                return r.ReadToEnd();
        }

        private static void EnsureTls12()
        {
            // net40 has no SecurityProtocolType.Tls12 constant; the runtime (4.5+) honours the raw value.
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch (Exception) { }
            AllowParallelCalls();
        }

        /// <summary>
        /// .NET Framework allows 2 connections per host by default, which silently serializes parallel model calls
        /// (6 per-section reviews ran 2 at a time). Raise it once for the process.
        /// </summary>
        public static void AllowParallelCalls()
        {
            if (ServicePointManager.DefaultConnectionLimit < 32) ServicePointManager.DefaultConnectionLimit = 32;
        }
    }
}
