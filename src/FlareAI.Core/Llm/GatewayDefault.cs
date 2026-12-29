using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Llm
{
    /// <summary>
    /// The model a gateway is asked for where neither the writer nor the team named one. The gateway says which models the
    /// key may use (GET /v1/models lists only those), so the default is always one it allows: OpenAI's default model, else
    /// Anthropic's, else the allowed model with the lowest list price. A gateway that can't give its list is asked for the first
    /// two. Remembered per address and key until Flare closes, and so is a default the gateway refused, which is not asked for again.
    /// </summary>
    public static class GatewayDefault
    {
        /// <summary>Fetches one page of JSON for a URL; a test passes its own.</summary>
        public delegate string Fetcher(string url, string key, int timeoutSeconds);

        private const int TimeoutSeconds = 15;
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, string> Known = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>The gateways whose list couldn't be read, so their default is a guess.</summary>
        private static readonly HashSet<string> Guessed = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, HashSet<string>> RefusedModels = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        /// <summary>The default before the gateway has been asked: OpenAI's default model, in the gateway's form.</summary>
        public static string Preferred { get { return Wanted().First(); } }

        /// <summary>The default for this address and key, without asking the gateway.</summary>
        public static string Current(string baseUrl, string key)
        {
            string model;
            lock (Gate) return Known.TryGetValue(Id(baseUrl, key), out model) ? model : Preferred;
        }

        /// <summary>The default for this address and key. The first time, it asks the gateway, so call it off the UI thread.</summary>
        public static string Resolve(string baseUrl, string key, Fetcher fetch = null, CancellationToken cancel = default(CancellationToken))
        {
            var id = Id(baseUrl, key);
            string model;
            lock (Gate) if (Known.TryGetValue(id, out model)) return model;
            try { List(baseUrl, key, TimeoutSeconds, fetch, cancel); }
            catch (LlmException ex) { Diagnostics.Log("Gateway models: " + LlmErrors.Scrub(ex.Message, key)); }
            lock (Gate)
            {
                // Without a list the guess is kept too, so a gateway whose list is slow or broken doesn't hold up every request.
                // If the guess is wrong the gateway refuses it, and Refused goes on from there.
                if (Known.TryGetValue(id, out model)) return model;
                Guessed.Add(id);
                return Known[id] = Guess(id) ?? Preferred;
            }
        }

        /// <summary>The first of the models wanted that this gateway hasn't refused, or null.</summary>
        private static string Guess(string id) { return Wanted().FirstOrDefault(m => !WasRefused(id, m)); }

        /// <summary>
        /// The gateway refused its default: the next one to ask for, from its list as it is now, or null when it has refused
        /// them all. After that the first one is asked for again, in case the key is allowed more by then. A list that couldn't
        /// be read is tried again only once there is nothing left to guess.
        /// </summary>
        public static string Refused(string baseUrl, string key, string model, Fetcher fetch = null, CancellationToken cancel = default(CancellationToken))
        {
            var id = Id(baseUrl, key);
            lock (Gate)
            {
                HashSet<string> refused;
                if (!RefusedModels.TryGetValue(id, out refused)) RefusedModels[id] = refused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                refused.Add(model);
                Known.Remove(id);
                var guess = Guessed.Contains(id) ? Guess(id) : null;
                if (guess != null) return Known[id] = guess;
            }
            Diagnostics.Log("Gateway: the default " + model + " was refused");
            var next = Resolve(baseUrl, key, fetch, cancel);
            lock (Gate)
            {
                if (!WasRefused(id, next)) return next;
                RefusedModels.Remove(id);
                Known.Remove(id);   // the next request reads the list: a model guessed here could be one the gateway doesn't have
                return null;
            }
        }

        private static bool WasRefused(string id, string model)
        {
            HashSet<string> refused;
            return RefusedModels.TryGetValue(id, out refused) && refused.Contains(model);
        }

        /// <summary>Asks for the default ahead of the first AI command (off the UI thread), when these settings leave a model on Default.</summary>
        public static void Warm(Settings.PluginSettings s)
        {
            if (s == null || s.AiOff || s.Provider != Settings.LlmProvider.Bifrost) return;
            if (!string.IsNullOrEmpty(s.Model) && !string.IsNullOrEmpty(s.FastModel) && !string.IsNullOrEmpty(s.DeepModel)) return;
            var key = s.ResolveApiKey();
            string url, error;
            if (string.IsNullOrEmpty(key) || !LlmErrors.TryNormalizeBaseUrl(s.BaseUrl, out url, out error)) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Resolve(url, key); }
                catch (Exception ex) { Diagnostics.Log("gateway models", ex); }
            });
        }

        /// <summary>The models the gateway allows this key, and remembers the default among them.</summary>
        /// <param name="timeoutSeconds">For the whole list, however many pages it has.</param>
        public static IList<ModelInfo> List(string baseUrl, string key, int timeoutSeconds, Fetcher fetch = null, CancellationToken cancel = default(CancellationToken))
        {
            if (string.IsNullOrEmpty(key)) throw new LlmException("No gateway key yet.");
            string root, error;
            if (!LlmErrors.TryNormalizeBaseUrl(baseUrl, out root, out error)) throw new LlmException(error);
            var all = new List<ModelInfo>();
            string next = null;
            fetch = fetch ?? ((u, k, t) => Http(u, k, t, cancel));
            var ends = DateTime.UtcNow.AddSeconds(timeoutSeconds);
            for (var page = 0; page < 20; page++)   // a hard stop against a server that never ends
            {
                var left = (int)Math.Ceiling((ends - DateTime.UtcNow).TotalSeconds);
                if (left <= 0) throw new LlmException("The gateway took too long to list its models.", 0, null, LlmFailure.Network);
                var json = fetch(root + "/v1/models" + (next == null ? "" : "?page_token=" + Uri.EscapeDataString(next)), key, left);
                next = Parse(json, all);
                if (string.IsNullOrEmpty(next)) break;
            }
            var id = Id(baseUrl, key);
            string pick;
            lock (Gate) pick = Pick(all.Where(m => !WasRefused(id, m.Id))) ?? Pick(all);
            if (pick != null)
            {
                lock (Gate) { Known[id] = pick; Guessed.Remove(id); }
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
                         ?? ids.FirstOrDefault(id => Is(id, bare));
                if (found != null) return found;
            }
            // A list can also hold embedding or speech models, so a model providers.json knows comes before one it doesn't.
            return ids.Where(id => Providers.Price(null, id) != null).OrderBy(id => Providers.Price(null, id)[1]).FirstOrDefault()
                ?? ids.FirstOrDefault(id => id.IndexOf("embed", StringComparison.OrdinalIgnoreCase) < 0) ?? ids.FirstOrDefault();
        }

        /// <summary>
        /// Whether the name a provider lists is this model: its own name, or with a region before it and a version after it
        /// ("us.anthropic.claude-haiku-5-5-v1:0", "gpt-6-luna-2026-07-09"), but not another model whose name starts the same.
        /// </summary>
        private static bool Is(string id, string bare)
        {
            return Regex.IsMatch(Last(id), @"(^|\.)" + Regex.Escape(bare) + @"(-\d{8}|-\d{4}-\d\d-\d\d)?(-v\d+)?([:@].*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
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

        private static string Http(string url, string key, int timeoutSeconds, CancellationToken cancel)
        {
            return AnthropicModels.Get(url, timeoutSeconds, "the gateway", key, http => http.Headers["x-bf-vk"] = key, cancel);
        }
    }
}
