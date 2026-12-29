using System;
using System.Collections.Generic;
using System.Linq;
using FlareAI.Core.Settings;

namespace FlareAI.Core.Llm
{
    public enum ConnectionOutcome { Connected, Unreachable, KeyRejected, ModelNotAllowed, BudgetExhausted, Other }

    public sealed class ConnectionResult
    {
        public ConnectionOutcome Outcome { get; set; }
        public string Message { get; set; }
        public bool Ok { get { return Outcome == ConnectionOutcome.Connected; } }
    }

    /// <summary>One minimal request with the settings as typed (not yet saved), reported in terms an author can act on.</summary>
    public static class ConnectionTest
    {
        public static ConnectionResult Run(LlmProvider provider, string baseUrl, string key, string model, int timeoutSeconds)
        {
            return Run(provider, baseUrl, key, model, timeoutSeconds, null);
        }

        /// <summary>
        /// Tests the provider chosen in <paramref name="probe"/> (not yet saved), with this key: one request to each model the
        /// three tiers use, the team's models.json in <paramref name="guideRoot"/> included, so a refused one doesn't pass.
        /// </summary>
        public static ConnectionResult Run(PluginSettings probe, string key, string guideRoot = null)
        {
            var gateway = probe.Provider == LlmProvider.Bifrost;
            var compatible = probe.Provider == LlmProvider.Compatible;
            var def = compatible ? Providers.Find(probe.CurrentProvider) : null;
            key = (key ?? "").Trim();
            if (key.Length == 0 && (def == null || !def.KeyOptional)) return Fail(ConnectionOutcome.Other, "Add the " + (gateway ? "gateway key" : "API key") + " first, then test.");
            if (key.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) >= 0) return Fail(ConnectionOutcome.KeyRejected, "The key contains spaces or line breaks. Paste it again in full.");
            ILlmClient client;
            try { client = LlmClientFactory.Build(probe, key, Math.Min(Math.Max(10, probe.TimeoutSeconds), 30)); }
            catch (LlmException ex) { return Fail(ex.Failure == LlmFailure.Auth ? ConnectionOutcome.KeyRejected : ConnectionOutcome.Other, LlmErrors.Scrub(ex.Message, key)); }
            var routing = probe.Routing(guideRoot);
            var tried = new List<string>();
            var answered = new List<string>();
            foreach (var tier in new[] { Routing.Standard, Routing.Fast, Routing.Deep })
            {
                var model = routing.Tier(tier).Model;
                var byDefault = gateway && routing.Tier(tier).IsDefault;
                if (gateway) model = BifrostClient.ModelName(byDefault ? GatewayDefault.Resolve(probe.BaseUrl, key) : model);
                if (tried.Contains(model, StringComparer.OrdinalIgnoreCase)) continue;
                // Reasoning models spend part of the ceiling before the first word, so only Anthropic's is tight.
                string name;
                var result = Send(() => client, key, gateway || compatible ? 512 : 16, model, out name);
                if (byDefault && result.Outcome == ConnectionOutcome.ModelNotAllowed)   // as an AI command would go on to the next one
                {
                    var next = GatewayDefault.Refused(probe.BaseUrl, key, model);
                    if (next != null) result = Send(() => client, key, 512, model = next, out name);
                }
                if (!result.Ok)
                {
                    // An address or a key that fails on the first request is not about that model.
                    if (tried.Count > 0 || result.Outcome != ConnectionOutcome.Unreachable && result.Outcome != ConnectionOutcome.KeyRejected)
                        result.Message = "The " + tier + " model, " + model + ", didn't pass. " + result.Message;
                    return result;
                }
                tried.Add(model);
                if (!string.IsNullOrEmpty(name) && !answered.Contains(name)) answered.Add(name);
            }
            return new ConnectionResult { Outcome = ConnectionOutcome.Connected, Message = Connected(string.Join(", ", answered.ToArray())) };
        }

        /// <param name="client">Test seam: a client to use instead of building one.</param>
        public static ConnectionResult Run(LlmProvider provider, string baseUrl, string key, string model, int timeoutSeconds, ILlmClient client)
        {
            var gateway = provider == LlmProvider.Bifrost;
            key = (key ?? "").Trim();
            if (key.Length == 0) return Fail(ConnectionOutcome.Other, "Add the " + (gateway ? "gateway key" : "API key") + " first, then test.");
            if (key.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) >= 0) return Fail(ConnectionOutcome.KeyRejected, "The key contains spaces or line breaks. Paste it again in full.");
            string answered;
            if (client != null) return Send(() => client, key, 16, null, out answered);
            string url, err;
            if (!gateway && string.IsNullOrEmpty((baseUrl ?? "").Trim())) baseUrl = PluginSettings.DefaultAnthropicBaseUrl;
            if (!LlmErrors.TryNormalizeBaseUrl(baseUrl, out url, out err)) return Fail(ConnectionOutcome.Other, err);
            var timeout = Math.Min(Math.Max(10, timeoutSeconds), 30);
            // A gateway model may be a reasoning model, which spends part of the ceiling before the first word.
            return Send(() => gateway ? (ILlmClient)new BifrostClient(url, key, model, timeout) : new AnthropicClient(url, key, model, timeout), key, gateway ? 512 : 16, null, out answered);
        }

        private static string Connected(string answered) { return "Connected" + (string.IsNullOrEmpty(answered) ? "" : ": " + answered + " answered") + "."; }

        private static ConnectionResult Send(Func<ILlmClient> client, string key, int maxTokens, string model, out string answered)
        {
            answered = null;
            try
            {
                var resp = client().Complete(new LlmRequest { Task = "connection-test", User = "Reply with the single word OK.", Model = model, MaxTokens = maxTokens });
                answered = resp.Model;
                return new ConnectionResult { Outcome = ConnectionOutcome.Connected, Message = Connected(resp.Model) };
            }
            catch (LlmException ex)
            {
                if (ex.Failure == LlmFailure.Truncated) return new ConnectionResult { Outcome = ConnectionOutcome.Connected, Message = "Connected." };
                ConnectionOutcome o;
                switch (ex.Failure)
                {
                    case LlmFailure.Network: o = ConnectionOutcome.Unreachable; break;
                    case LlmFailure.Auth: o = ConnectionOutcome.KeyRejected; break;
                    case LlmFailure.ModelDenied: o = ConnectionOutcome.ModelNotAllowed; break;
                    case LlmFailure.Budget: o = ConnectionOutcome.BudgetExhausted; break;
                    default: o = ConnectionOutcome.Other; break;
                }
                return Fail(o, LlmErrors.Scrub(ex.Message, key));
            }
            catch (Exception ex)
            {
                return Fail(ConnectionOutcome.Other, "The test failed: " + LlmErrors.Scrub(ex.Message, key));
            }
        }

        private static ConnectionResult Fail(ConnectionOutcome o, string message) { return new ConnectionResult { Outcome = o, Message = message }; }
    }
}
