using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Llm
{
    /// <summary>
    /// The model a gateway is asked for where neither the writer nor the team named one. The gateway says which models the
    /// key may use (GET /v1/models lists only those), so the default is always one it allows: OpenAI's default model, else
    /// Anthropic's, else the allowed model with the lowest list price. Remembered per address and key until Flare closes.
    /// </summary>
    public static class GatewayDefault
    {
        /// <summary>Fetches one page of JSON for a URL; a test passes its own.</summary>
        public delegate string Fetcher(string url, string key, int timeoutSeconds);

        private const int TimeoutSeconds = 15;
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, string> Known = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The default before the gateway has been asked: OpenAI's default model, in the gateway's form.</summary>
        public static string Preferred { get { return Wanted().First(); } }

        /// <summary>The default for this address and key, without asking the gateway.</summary>
        public static string Current(string baseUrl, string key)
        {
            string model;
            lock (Gate) return Known.TryGetValue(Id(baseUrl, key), out model) ? model : Preferred;
        }

        /// <summary>The default for this address and key. The first time, it asks the gateway, so call it off the UI thread.</summary>
        public static string Resolve(string baseUrl, string key, Fetcher fetch = null)
        {
            var id = Id(baseUrl, key);
            string model;
            lock (Gate) if (Known.TryGetValue(id, out model)) return model;
            try { List(baseUrl, key, TimeoutSeconds, fetch); }
            catch (LlmException ex)
            {
                Diagnostics.Log("Gateway models: " + LlmErrors.Scrub(ex.Message, key));
                // A gateway with no model list isn't asked again. After any other failure the next request asks again.
                if (ex.StatusCode == 404 || ex.StatusCode == 405 || ex.StatusCode == 501) lock (Gate) Known[id] = Preferred;
            }
            return Current(baseUrl, key);
        }

        /// <summary>Forgets the default after the gateway refused it, so the next request asks which models are allowed now.</summary>
        public static void Forget(string baseUrl, string key) { lock (Gate) Known.Remove(Id(baseUrl, key)); }

        /// <summary>Asks for the default ahead of the first AI command (off the UI thread), when these settings leave a model on Default.</summary>
        public static void Warm(Settings.PluginSettings s)
        {
            if (s == null || s.AiOff || s.Provider != Settings.LlmProvider.Bifrost) return;
            if (!string.IsNullOrEmpty(s.Model) && !string.IsNullOrEmpty(s.FastModel) && !string.IsNullOrEmpty(s.DeepModel)) return;
            var key = s.ResolveApiKey();
            string url, error;
            if (string.IsNullOrEmpty(key) || !LlmErrors.TryNormalizeBaseUrl(s.BaseUrl, out url, out error)) return;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Resolve(url, key); }
                catch (Exception ex) { Diagnostics.Log("gateway models", ex); }
            });
        }

        /// <summary>The models the gateway allows this key, and remembers the default among them.</summary>
        public static IList<ModelInfo> List(string baseUrl, string key, int timeoutSeconds, Fetcher fetch = null)
        {
            if (string.IsNullOrEmpty(key)) throw new LlmException("No gateway key yet.");
            string root, error;
            if (!LlmErrors.TryNormalizeBaseUrl(baseUrl, out root, out error)) throw new LlmException(error);
            var all = new List<ModelInfo>();
            string next = null;
            for (var page = 0; page < 20; page++)   // a hard stop against a server that never ends
            {
                var json = (fetch ?? Http)(root + "/v1/models" + (next == null ? "" : "?page_token=" + Uri.EscapeDataString(next)), key, timeoutSeconds);
                next = Parse(json, all);
                if (string.IsNullOrEmpty(next)) break;
            }
            var pick = Pick(all);
            if (pick != null)
            {
                lock (Gate) Known[Id(baseUrl, key)] = pick;
                Diagnostics.Log("Gateway: " + all.Count + " models allowed, default " + pick);
            }
            return all;
        }

        /// <summary>Adds the page's models to <paramref name="into"/>; returns the token of the next page, or null.</summary>
        public static string Parse(string json, IList<ModelInfo> into)
        {
            JObject o;
            try { o = JObject.Parse(json); }
            catch (Exception) { throw new LlmException("The gateway's model list wasn't in the expected format."); }
            foreach (var m in (o["data"] as JArray ?? new JArray()).OfType<JObject>())
            {
                var id = m["id"] is JValue ? (string)m["id"] : null;
                if (Routing.IsGatewayModelName(id)) into.Add(new ModelInfo { Id = id });
            }
            return o["next_page_token"] is JValue ? (string)o["next_page_token"] : null;
        }

        /// <summary>The default among the models a gateway allows, or null when it lists none.</summary>
        public static string Pick(IEnumerable<ModelInfo> allowed)
        {
            var ids = allowed.Select(m => m.Id).Where(id => !string.IsNullOrEmpty(id)).ToList();
            foreach (var want in Wanted())
            {
                // As its own provider's model first, then through another one ("azure/gpt-6-luna", "bedrock/anthropic.claude-haiku-5-5").
                var bare = want.Substring(want.IndexOf('/') + 1);
                var found = ids.FirstOrDefault(id => string.Equals(BifrostClient.ModelName(id), want, StringComparison.OrdinalIgnoreCase))
                         ?? ids.FirstOrDefault(id => string.Equals(Last(id), bare, StringComparison.OrdinalIgnoreCase) || Last(id).EndsWith("." + bare, StringComparison.OrdinalIgnoreCase));
                if (found != null) return found;
            }
            // A list can also hold embedding or speech models, so a model providers.json knows comes before one it doesn't.
            return ids.Where(id => Providers.Price(null, id) != null).OrderBy(id => Providers.Price(null, id)[1]).FirstOrDefault() ?? ids.FirstOrDefault();
        }

        private static string Last(string id) { return id.Substring(id.LastIndexOf('/') + 1); }

        private static IEnumerable<string> Wanted()
        {
            foreach (var id in new[] { Providers.Preferred, Providers.Anthropic })
            {
                var def = Providers.Find(id);
                var model = def == null ? null : def.DefaultModel(Routing.Standard);
                if (!string.IsNullOrEmpty(model)) yield return id + "/" + model;
            }
        }

        /// <summary>The address and key as one name that doesn't hold the key.</summary>
        private static string Id(string baseUrl, string key) { return RequestKey.Hash((Providers.Server(baseUrl) ?? "") + "\n" + (key ?? "")); }

        private static string Http(string url, string key, int timeoutSeconds)
        {
            return AnthropicModels.Get(url, timeoutSeconds, "the gateway", key, http => http.Headers["x-bf-vk"] = key);
        }
    }
}
