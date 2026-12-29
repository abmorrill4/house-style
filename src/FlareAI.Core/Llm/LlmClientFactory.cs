using FlareAI.Core.Settings;

namespace FlareAI.Core.Llm
{
    public static class LlmClientFactory
    {
        /// <summary>Shown when an AI command runs while the writer chose "No AI (style rules only)".</summary>
        public const string AiOffMessage = "AI is off. To turn it on, select AI Off on the House Style tab, or change it on the AI tab in Settings.";

        public static ILlmClient Create(PluginSettings s)
        {
            if (s.AiOff) throw new LlmException(AiOffMessage);
            return Build(s, s.ResolveApiKey(), s.TimeoutSeconds);
        }

        /// <summary>A client for these settings with this key, without looking at the AI switch (Test connection).</summary>
        public static ILlmClient Build(PluginSettings s, string key, int timeoutSeconds)
        {
            if (s.Provider == LlmProvider.Bifrost) return new BifrostClient(s.BaseUrl, key, s.Model, timeoutSeconds);
            if (s.Provider == LlmProvider.AnthropicDirect) return new AnthropicClient(s.BaseUrl, key, s.ModelFor(Routing.Standard), timeoutSeconds);
            var def = Providers.Get(s.ProviderId);
            var model = s.ModelFor(Routing.Standard);
            if (string.IsNullOrEmpty(model)) throw new LlmException("No model chosen. Open House Style > Settings and enter a model name.", 0, null, LlmFailure.Auth);
            switch (def.Api)
            {
                case "gemini":
                    return new GeminiClient(def, s.BaseUrl, key, model, timeoutSeconds);
                case "anthropic":
                    if (string.IsNullOrEmpty(key)) throw new LlmException("No API key configured. Open House Style > Settings.", 0, null, LlmFailure.Auth);
                    return new AnthropicClient(ResolveBaseUrl(def, s.BaseUrl), key, model, timeoutSeconds, def);
                default:
                    return new OpenAiClient(def, s.BaseUrl, key, model, timeoutSeconds);
            }
        }

        /// <summary>Why these settings can't read a PDF for a task, or null when they can (or only the answer will tell).</summary>
        public static LlmException PdfProblem(PluginSettings s, string guideRoot, string task = "extract")
        {
            if (s.Provider == LlmProvider.Bifrost)
            {
                var model = BifrostClient.ModelName(s.Routing(guideRoot).For(task).Model);
                return BifrostClient.TakesPdf(model) ? null : LlmErrors.NoPdfModel(model);
            }
            var def = Providers.Find(s.CurrentProvider);
            return def != null && !def.TakesPdf ? LlmErrors.NoPdf(def.Name) : null;
        }

        /// <summary>The wire form of a request for these settings (null: Anthropic), made without a key or an address.</summary>
        public static string Wire(PluginSettings s, LlmRequest request)
        {
            if (s != null && s.Provider == LlmProvider.Bifrost) return "gateway\n" + BifrostClient.BuildBody(null, request);
            var def = s != null && s.Provider == LlmProvider.Compatible ? Providers.Find(s.ProviderId) : null;
            if (def == null) return "anthropic\n" + AnthropicClient.BuildBody(null, request);
            var model = s.ModelFor(Routing.Standard);
            var route = def.Route(s.BaseUrl);
            switch (def.Api)
            {
                case "gemini": return route + "\n" + GeminiClient.WireBody(def, model, request);
                case "anthropic": return route + "\n" + AnthropicClient.BuildBody(model, request);
                default: return route + "\n" + OpenAiClient.BuildBody(def, model, request);
            }
        }

        /// <summary>
        /// The address requests go to: the provider's own, or the typed one (https unless it is on this computer), with the
        /// provider's usual path added when the typed address has none.
        /// </summary>
        public static string ResolveBaseUrl(ProviderDef def, string typed)
        {
            var input = def.EditableUrl && !string.IsNullOrEmpty((typed ?? "").Trim()) ? typed : def.BaseUrl;
            string url, error;
            if (!LlmErrors.TryNormalizeApiUrl(input, def.DefaultPath, out url, out error)) throw new LlmException(error, 0, null, LlmFailure.Auth);
            return url;
        }
    }
}
