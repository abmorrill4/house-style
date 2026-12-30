using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Llm
{
    /// <summary>One JSON POST over HttpWebRequest, with the failures every client reports the same way.</summary>
    internal static class LlmHttp
    {
        public static void Prepare()
        {
            // net40 has no SecurityProtocolType.Tls12 constant; the runtime (4.5+) honours the raw value.
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch (Exception) { }
            AnthropicClient.AllowParallelCalls();
        }

        /// <summary>
        /// What a test run does when it is about to reach a model: it ends the test process, so the build fails even where
        /// the call's failure would have been caught. Only a test replaces it.
        /// </summary>
        internal static Action<string> LiveCallInTest = url =>
            Environment.FailFast("A test tried to call a live model at " + new Uri(url).Host + ". Give it a scripted or recorded client.");

        /// <summary>Whether the address is one a model could answer from: not this computer and not a name reserved for examples.</summary>
        internal static bool IsLive(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.IsLoopback) return false;
            var host = "." + uri.Host.ToLowerInvariant().TrimEnd('.');
            return !new[] { ".test", ".example", ".invalid", ".localhost", ".example.com", ".example.net", ".example.org" }
                .Any(end => host.EndsWith(end, StringComparison.Ordinal));
        }

        /// <summary>Every request to a model passes here first. It does nothing outside the test projects.</summary>
        internal static void Sending(string url)
        {
            if (Paths.TestProfile != null && IsLive(url)) LiveCallInTest(url);
        }

        /// <param name="who">The provider's name in messages; null for the company gateway.</param>
        /// <param name="headers">Adds the key and any other header.</param>
        /// <param name="parse">Reads a 2xx body.</param>
        public static T Post<T>(string url, byte[] payload, int timeoutMs, string baseUrl, string key, bool gateway, string who,
                                Action<HttpWebRequest> headers, Func<string, T> parse, CancellationToken cancel = default(CancellationToken))
        {
            Sending(url);
            var http = (HttpWebRequest)WebRequest.Create(url);
            http.Method = "POST";
            http.ContentType = "application/json";
            http.Accept = "application/json";
            http.Timeout = timeoutMs;
            http.ReadWriteTimeout = timeoutMs;
            http.AllowAutoRedirect = false;
            http.UserAgent = "FlareAI/0.1 (MadCap Flare plugin)";
            FlareAI.Core.Update.LoopbackProxy.Apply(http);
            headers(http);
            http.ContentLength = payload.Length;
            cancel.ThrowIfCancellationRequested();
            using (cancel.Register(http.Abort))
            try
            {
                using (var s = http.GetRequestStream()) s.Write(payload, 0, payload.Length);
                using (var r = (HttpWebResponse)http.GetResponse())
                {
                    if ((int)r.StatusCode >= 300 && (int)r.StatusCode < 400) throw LlmErrors.FromRedirect((int)r.StatusCode);
                    return parse(ReadAll(r));
                }
            }
            // An aborted connection fails in several ways; the writer canceling is the reason for all of them.
            catch (Exception) when (cancel.IsCancellationRequested) { throw new OperationCanceledException(cancel); }
            catch (JsonException jex) { throw LlmErrors.FromMalformed(jex, gateway, who); }
            catch (IOException ioex) { throw LlmErrors.FromDropped(ioex, gateway, baseUrl, who); }
            catch (WebException wex)
            {
                var r = wex.Response as HttpWebResponse;
                if (r == null) throw LlmErrors.FromNetwork(wex, gateway, baseUrl, who);
                var text = ReadAll(r);
                throw LlmErrors.FromHttp((int)r.StatusCode, Detail(text), gateway, key, who, r.Headers["Retry-After"]);
            }
        }

        /// <summary>The provider's words about an error, with its status or code, so the failure can be classified.</summary>
        public static string Detail(string body)
        {
            try
            {
                var o = JToken.Parse(body);
                if (o is JArray && ((JArray)o).Count > 0) o = o[0];   // Gemini streams and some proxies wrap the error in a list
                var error = o["error"];
                if (error is JObject)
                {
                    var message = (string)error["message"];
                    if (message == null) return body;
                    var code = error["code"] != null && error["code"].Type == JTokenType.String ? (string)error["code"] : null;
                    var extra = code ?? (string)error["status"];
                    if (error["details"] is JArray)
                        foreach (var d in (JArray)error["details"])
                            if (d["reason"] != null) extra = extra + " " + (string)d["reason"];
                    return extra == null ? message : message + " (" + extra + ")";
                }
                if (error != null) return error.ToString();
                return (string)(o["message"] ?? o["detail"]) ?? body;
            }
            catch (Exception) { return body; }
        }

        private static string ReadAll(HttpWebResponse resp)
        {
            using (var s = resp.GetResponseStream())
            using (var r = new StreamReader(s, Encoding.UTF8))
                return r.ReadToEnd();
        }
    }
}
