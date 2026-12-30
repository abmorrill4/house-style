using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Llm
{
    /// <summary>One model the key can use.</summary>
    public sealed class ModelInfo
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        /// <summary>"Claude Sonnet 5.5 — claude-sonnet-5-5"</summary>
        public override string ToString() { return string.IsNullOrEmpty(DisplayName) ? Id : DisplayName + " — " + Id; }
    }

    /// <summary>GET {baseUrl}/v1/models: the models a key can use, so Settings can offer a pick list.</summary>
    public static class AnthropicModels
    {
        /// <summary>Fetches one page of JSON for a URL; injectable so paging and parsing are testable without a network.</summary>
        public delegate string Fetcher(string url, string apiKey, int timeoutSeconds);

        public static IList<ModelInfo> List(string baseUrl, string apiKey, int timeoutSeconds)
        {
            return List(baseUrl, apiKey, timeoutSeconds, Http);
        }

        public static IList<ModelInfo> List(string baseUrl, string apiKey, int timeoutSeconds, Fetcher fetch)
        {
            if (string.IsNullOrEmpty(apiKey)) throw new LlmException("No API key yet.");
            string root, urlError;
            if (!LlmErrors.TryNormalizeBaseUrl(string.IsNullOrEmpty((baseUrl ?? "").Trim()) ? "https://api.anthropic.com" : baseUrl, out root, out urlError)) throw new LlmException(urlError);
            var all = new List<ModelInfo>();
            string after = null;
            for (var page = 0; page < 20; page++)   // a hard stop against a server that never ends
            {
                var url = root + "/v1/models?limit=1000" + (after == null ? "" : "&after_id=" + Uri.EscapeDataString(after));
                string json;
                try { json = fetch(url, apiKey, timeoutSeconds); }
                catch (LlmException) { throw; }
                catch (Exception ex) { throw new LlmException("Couldn't reach Anthropic: " + Scrub(ex.Message, apiKey), 0, null, LlmFailure.Network); }
                bool more;
                after = Parse(json, all, out more);
                if (!more || string.IsNullOrEmpty(after)) break;
            }
            return all;
        }

        /// <summary>Adds the page's models to <paramref name="into"/>; returns the cursor for the next page.</summary>
        public static string Parse(string json, IList<ModelInfo> into, out bool hasMore)
        {
            JObject o;
            try { o = JObject.Parse(json); }
            catch (Exception) { throw new LlmException("Anthropic's model list wasn't in the expected format."); }
            foreach (var m in o["data"] as JArray ?? new JArray())
            {
                var id = (string)m["id"];
                if (string.IsNullOrEmpty(id)) continue;
                into.Add(new ModelInfo { Id = id, DisplayName = (string)m["display_name"] });
            }
            hasMore = (bool?)o["has_more"] ?? false;
            return (string)o["last_id"];
        }

        private static string Http(string url, string apiKey, int timeoutSeconds)
        {
            return Get(url, timeoutSeconds, "Anthropic", apiKey, http =>
            {
                http.Headers["x-api-key"] = apiKey;
                http.Headers["anthropic-version"] = AnthropicClient.ApiVersion;
            });
        }

        /// <summary>
        /// One GET of a model list, with failures in words Settings can show. A gateway's list is read here too. The timeout is
        /// for the whole answer, because the ones on the request start again with every byte that arrives.
        /// </summary>
        internal static string Get(string url, int timeoutSeconds, string who, string apiKey, Action<HttpWebRequest> authorize, CancellationToken cancel = default(CancellationToken))
        {
            var name = char.ToUpperInvariant(who[0]) + who.Substring(1);
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch (Exception) { }
            LlmHttp.Sending(url);
            var http = (HttpWebRequest)WebRequest.Create(url);
            http.Method = "GET";
            http.Accept = "application/json";
            http.Timeout = http.ReadWriteTimeout = timeoutSeconds * 1000;
            http.UserAgent = "FlareAI/0.1 (MadCap Flare plugin)";
            http.AllowAutoRedirect = false;
            FlareAI.Core.Update.LoopbackProxy.Apply(http);
            authorize(http);
            cancel.ThrowIfCancellationRequested();
            using (cancel.Register(http.Abort))
            using (new Timer(_ => http.Abort(), null, timeoutSeconds * 1000, Timeout.Infinite))
            try
            {
                using (var r = (HttpWebResponse)http.GetResponse())
                {
                    if ((int)r.StatusCode >= 300 && (int)r.StatusCode < 400) throw LlmErrors.FromRedirect((int)r.StatusCode);
                    using (var s = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                        return s.ReadToEnd();
                }
            }
            catch (Exception) when (cancel.IsCancellationRequested) { throw new OperationCanceledException(cancel); }
            catch (LlmException) { throw; }
            catch (Exception ex)
            {
                // A connection dropped or stopped while the answer is read is an IOException, not a WebException.
                var wex = ex as WebException;
                var r = wex == null ? null : wex.Response as HttpWebResponse;
                if (r == null) throw new LlmException("Couldn't reach " + who + ". Check your connection.", 0, null, LlmFailure.Network);
                var code = (int)r.StatusCode;
                if (code == 401 || code == 403) throw new LlmException("The key was rejected.", code);
                if (code == 404) throw new LlmException("This address doesn't offer a model list.", code);
                if (code == 429) throw new LlmException(name + " is busy. Try again in a moment.", code);
                throw new LlmException(name + " couldn't list models (error " + code + ").", code);
            }
        }

        private static string Scrub(string message, string key)
        {
            return string.IsNullOrEmpty(key) || message == null ? message : message.Replace(key, "***");
        }
    }
}
