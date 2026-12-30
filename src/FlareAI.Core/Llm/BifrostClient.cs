using System;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Llm
{
    /// <summary>
    /// Bifrost gateway transport: POST {gateway}/v1/chat/completions (OpenAI-compatible) with the virtual key in x-bf-vk.
    /// </summary>
    public sealed class BifrostClient : ILlmClient
    {
        private readonly string _baseUrl;
        private readonly string _virtualKey;
        private readonly string _model;
        private readonly int _timeoutMs;

        /// <summary>
        /// The name the gateway is asked for, in Bifrost's provider/model form ("openai/gpt-6-luna"). A bare Claude name (as in
        /// a team's models.json) is Anthropic's; any other name is sent as written. Blank is the default model (<see cref="GatewayDefault"/>).
        /// </summary>
        public static string ModelName(string model)
        {
            var m = (model ?? "").Trim();
            if (m.Length == 0) return GatewayDefault.Preferred;
            return m.IndexOf('/') < 0 && m.StartsWith("claude-", StringComparison.OrdinalIgnoreCase) ? "anthropic/" + m : m;
        }

        public BifrostClient(string gatewayBaseUrl, string virtualKey, string model, int timeoutSeconds)
        {
            if (string.IsNullOrEmpty(gatewayBaseUrl)) throw new LlmException("No gateway URL configured. Open House Style > Settings.");
            if (string.IsNullOrEmpty(virtualKey)) throw new LlmException("No gateway key configured. Open House Style > Settings.");
            string url, err;
            if (!LlmErrors.TryNormalizeBaseUrl(gatewayBaseUrl, out url, out err)) throw new LlmException(err);
            _baseUrl = url;
            _virtualKey = virtualKey;
            _model = model;
            _timeoutMs = Math.Max(10, timeoutSeconds) * 1000;
            LlmHttp.Prepare();
        }

        /// <summary>Whether the gateway model's provider reads PDF files. A provider the file doesn't list is left to the gateway.</summary>
        public static bool TakesPdf(string model)
        {
            string bare;
            var owner = Providers.GatewayOwner(ModelName(model), out bare);
            return bare.IndexOf("claude", StringComparison.OrdinalIgnoreCase) >= 0 || Providers.ThroughGateway(owner).TakesPdf;
        }

        /// <summary>
        /// The body for the model asked for. What differs between providers (effort values, output ceiling field, PDF input,
        /// caching) follows the provider in the model's name: Claude models get Anthropic's cache markers, others the OpenAI
        /// shape with that provider's entry in providers.json.
        /// </summary>
        public static string BuildBody(string model, LlmRequest req)
        {
            var name = ModelName(string.IsNullOrEmpty(req.Model) ? model : req.Model);
            if (req.Documents != null && req.Documents.Count > 0 && !TakesPdf(name)) throw LlmErrors.NoPdfModel(name);
            string bare;
            var owner = Providers.GatewayOwner(name, out bare);
            if (bare.IndexOf("claude", StringComparison.OrdinalIgnoreCase) < 0)
            {
                var other = OpenAiClient.Body(Providers.ThroughGateway(owner), bare, req);
                other["model"] = name;
                return other.ToString(Formatting.None);
            }

            var messages = new JArray();
            // Block-level cache_control (a marker on the message itself is dropped by older gateways).
            var system = AnthropicClient.SystemBlocks(req);
            if (system != null) messages.Add(new JObject { ["role"] = "system", ["content"] = system });
            foreach (var turn in AnthropicClient.HistoryMessages(req)) messages.Add(turn);
            JToken content = req.User ?? "";
            if ((req.Images != null && req.Images.Count > 0) || (req.Documents != null && req.Documents.Count > 0))
            {
                var parts = new JArray();
                if (req.Documents != null)
                    foreach (var doc in req.Documents)
                        parts.Add(new JObject { ["type"] = "file", ["file"] = new JObject { ["filename"] = "notes.pdf", ["file_data"] = "data:" + doc.MediaType + ";base64," + doc.Base64 } });
                foreach (var img in req.Images ?? new System.Collections.Generic.List<LlmImage>())
                    parts.Add(new JObject { ["type"] = "image_url", ["image_url"] = new JObject { ["url"] = "data:" + img.MediaType + ";base64," + img.Base64 } });
                parts.Add(new JObject { ["type"] = "text", ["text"] = req.User ?? "" });
                content = parts;
            }
            messages.Add(new JObject { ["role"] = "user", ["content"] = content });
            var body = new JObject
            {
                ["model"] = name,
                ["messages"] = messages,
                ["max_tokens"] = req.MaxTokens > 0 ? req.MaxTokens : AnthropicClient.DefaultMaxTokens,
                ["stream"] = false
            };
            if (!string.IsNullOrEmpty(req.Effort)) body["reasoning_effort"] = req.Effort;
            if (req.Temperature != null) body["temperature"] = req.Temperature.Value;
            if (req.Schema != null)
                body["response_format"] = new JObject
                {
                    ["type"] = "json_schema",
                    ["json_schema"] = new JObject { ["name"] = (req.Task ?? "output").Replace("-", "_"), ["strict"] = true, ["schema"] = req.Schema }
                };
            return body.ToString(Formatting.None);
        }

        /// <summary>Whether nobody chose the model, so the gateway's default is asked for.</summary>
        private bool ByDefault(LlmRequest request) { return request.DefaultModel || string.IsNullOrEmpty(request.Model) && string.IsNullOrEmpty(_model); }

        /// <summary>The gateway's default model. The first time, it asks the gateway, so call it off the UI thread.</summary>
        public string FindDefault(CancellationToken cancel) { return GatewayDefault.Resolve(_baseUrl, _virtualKey, null, cancel); }

        public string Wire(LlmRequest request)
        {
            if (ByDefault(request)) request.Model = GatewayDefault.Current(_baseUrl, _virtualKey);
            return "gateway\n" + BuildBody(_model, request);
        }

        public LlmResponse Complete(LlmRequest request)
        {
            if (!ByDefault(request)) return Send(request);
            request.Model = GatewayDefault.Resolve(_baseUrl, _virtualKey, null, request.Cancel);
            try { return Send(request); }
            catch (LlmException ex) when (ex.Failure == LlmFailure.ModelDenied)
            {
                // The gateway gave no list, or lists a model it doesn't let the key use.
                var next = GatewayDefault.Refused(_baseUrl, _virtualKey, request.Model, null, request.Cancel);
                if (next == null) throw;
                request.Model = next;
            }
            return Send(request);
        }

        private LlmResponse Send(LlmRequest request)
        {
            var payload = Encoding.UTF8.GetBytes(BuildBody(_model, request));
            var result = LlmHttp.Post(_baseUrl + "/v1/chat/completions", payload, Math.Max(_timeoutMs, request.TimeoutSeconds * 1000), _baseUrl, _virtualKey, true, null,
                                      http => http.Headers["x-bf-vk"] = _virtualKey,
                                      json => { LlmErrors.ThrowIfErrorReply(json, true, _virtualKey); return Parse(json); }, request.Cancel);
            return AnthropicClient.Check(result, request);
        }

        public static LlmResponse Parse(string json) { return OpenAiClient.Parse(json); }
    }
}
