using System;
using System.IO;
using System.Net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Llm
{
    /// <summary>
    /// The one place AI failures become messages an author can act on, and where a typed Base URL is cleaned up.
    /// Messages never contain the key.
    /// </summary>
    public static class LlmErrors
    {
        /// <summary>
        /// Cleans a typed address: trims, adds https:// when there is no scheme, upgrades http:// to https:// except for a
        /// local gateway, and drops a trailing slash or /v1 (the clients add their own path). False with a message when
        /// it can't be an address.
        /// </summary>
        public static bool TryNormalizeBaseUrl(string input, out string url, out string error)
        {
            if (!TryNormalize(input, "gateway", out url, out error)) return false;
            // A pasted endpoint: the clients add their own path.
            foreach (var endpoint in new[] { "/chat/completions", "/v1/messages", "/v1" })
                if (url.EndsWith(endpoint, StringComparison.OrdinalIgnoreCase)) url = url.Substring(0, url.Length - endpoint.Length);
            return true;
        }

        /// <summary>Scheme, host, port and path as they will be used.</summary>
        private static bool TryNormalize(string input, string what, out string url, out string error)
        {
            url = null; error = null;
            var s = (input ?? "").Trim();
            var example = "https://" + what + ".example.com";
            if (s.Length == 0) { error = "Enter the " + what + " address, for example " + example + "."; return false; }
            if (s.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) >= 0) { error = "The address contains spaces. Paste it again, for example " + example + "."; return false; }
            Uri uri;
            if (s.IndexOf("://", StringComparison.Ordinal) < 0)   // http for this computer (Ollama and the like)
                s = (Uri.TryCreate("https://" + s, UriKind.Absolute, out uri) && uri.IsLoopback ? "http://" : "https://") + s;
            if (!Uri.TryCreate(s, UriKind.Absolute, out uri) || string.IsNullOrEmpty(uri.Host))
            {
                error = "That doesn't look like a web address. Use the form " + example + ".";
                return false;
            }
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            {
                error = "The address must start with https:// (or http:// for a " + what + " on this computer).";
                return false;
            }
            var scheme = uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback ? Uri.UriSchemeHttps : uri.Scheme;
            var path = uri.AbsolutePath.TrimEnd('/');
            // An explicit port survives, except that upgrading http to https drops http's own default (80).
            var port = uri.IsDefaultPort || uri.Scheme != scheme && uri.Port == 80 ? "" : ":" + uri.Port;
            var host = uri.HostNameType == UriHostNameType.IPv6 ? "[" + uri.Host.Trim('[', ']') + "]" : uri.Host;
            url = scheme + "://" + host + port + path;
            return true;
        }

        private const string TeamModels = " If your team sets the models, ask your style guide owner.";

        /// <summary>A gateway model whose provider can't read PDF files was asked to read one.</summary>
        public static LlmException NoPdfModel(string model)
        {
            return new LlmException(model + " can't read PDF files in House Style. Save the file as a Word or text file, or choose another model in Settings." + TeamModels, 0, null, LlmFailure.Contract);
        }

        /// <summary>A provider without PDF input was asked to read one.</summary>
        public static LlmException NoPdf(string provider)
        {
            return new LlmException(provider + " can't read PDF files in House Style. Save the file as a Word or text file, or choose another AI provider in Settings.", 0, null, LlmFailure.Contract);
        }

        /// <summary>
        /// Cleans a typed or configured API address. Unlike <see cref="TryNormalizeBaseUrl"/> it keeps the path
        /// ("/v1"), adding <paramref name="defaultPath"/> when there is none. http becomes https except on this computer.
        /// </summary>
        public static bool TryNormalizeApiUrl(string input, string defaultPath, out string url, out string error)
        {
            var typed = (input ?? "").Trim();
            var query = typed.IndexOfAny(new[] { '?', '#' });
            if (query >= 0) typed = typed.Substring(0, query);
            typed = typed.TrimEnd('/');
            if (typed.Length == 0) { url = null; error = "Enter the server address in the Base URL box."; return false; }
            if (!TryNormalize(typed, "server", out url, out error)) return false;
            var uri = new Uri(url);
            var path = uri.AbsolutePath.TrimEnd('/');
            var usual = defaultPath ?? "";
            // A pasted endpoint (".../chat/completions", Azure's ".../deployments/name/...") is cut back to the address.
            foreach (var endpoint in new[] { "/chat/completions", "/messages", "/responses" })
                if (path.EndsWith(endpoint, StringComparison.OrdinalIgnoreCase)) path = path.Substring(0, path.Length - endpoint.Length);
            if (usual == "/openai/v1")
            {
                var deployments = path.IndexOf("/deployments/", StringComparison.OrdinalIgnoreCase);
                if (deployments >= 0) path = path.Substring(0, deployments);
            }
            if (usual == "/anthropic" && path.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) path = path.Substring(0, path.Length - 3);
            if (path.Length == 0 || usual.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)) path = usual;
            url = uri.GetLeftPart(UriPartial.Authority) + path;
            return true;
        }

        /// <summary>A refused model in the few words the issues pane has room for (the exception's message is for dialogs).</summary>
        public static string RefusedModel(string model, bool teamSetsIt)
        {
            return "Your key can't use " + model + (teamSetsIt
                ? ", which your team sets. Ask your style guide owner."
                : ". Pick another model in Settings.");
        }

        /// <summary>An HTTP error from the provider, as a typed exception with a plain-language message.</summary>
        public static LlmException FromHttp(int status, string detail, bool gateway, string key, string provider = null, string retryAfter = null)
        {
            var d = (detail ?? "").ToLowerInvariant();   // classify on the raw text; only the shown text is scrubbed
            detail = Scrub(detail, key);
            var who = gateway ? "The gateway" : provider ?? "Anthropic";
            var keyName = gateway ? "gateway key" : "API key";
            // More text than the model's context holds, as each provider words it.
            if (status == 413 || status == 400 && (d.Contains("prompt is too long") || d.Contains("context_length_exceeded") || d.Contains("maximum context length")
                                                   || d.Contains("context window") || d.Contains("input token count") && d.Contains("exceed")))
                return new LlmException("This is too long for the AI model. Send less text at once.", status, null, LlmFailure.TooLong);
            if (status == 401 || d.Contains("api_key_invalid") || d.Contains("api key not valid"))
                return new LlmException(who + " rejected the key: check the " + keyName + " in Settings was pasted in full.", status, null, LlmFailure.Auth);
            if (status == 404 && !gateway && provider != null)
                return new LlmException(who + (HasAddressBox(provider)
                    ? " can't find that model or address. Check the model names and the Base URL in Settings."
                    : " can't find that model. Check the model names in Settings."), status, null, LlmFailure.ModelDenied);
            // A gateway also says this with other statuses; a provider only with 403.
            var refused = gateway && (d.Contains("no keys found") || d.Contains("model") && (d.Contains("not allowed") || d.Contains("not permitted")));
            if (refused || status == 403 && !d.Contains("budget"))
                // The team file wins over Settings for the gateway and Anthropic, so Settings alone can't always fix it.
                return new LlmException(gateway
                    ? "The gateway doesn't allow this model for your key. Ask your admin to add it to the virtual key's allow-list, or pick another model in Settings." + TeamModels
                    : "Your " + who + " key isn't allowed to use this model. Pick another model in Settings or check the key's permissions." + (provider == null ? TeamModels : ""), status, null, LlmFailure.ModelDenied);
            if (status == 402 || status == 429 || d.Contains("budget") || d.Contains("rate limit") || d.Contains("quota") || d.Contains("credit balance"))
            {
                var wait = WaitText(status == 429 ? retryAfter : null);
                return new LlmException(gateway
                    ? "The gateway says this key's budget or rate limit is used up. " + (wait ?? "Wait a while") + ", or ask your admin to raise the limit."
                    : who + " says the rate limit or credit is used up. " + (wait == null ? "Wait a moment, or check" : wait + ", or check") + " billing for this key.", status, null, LlmFailure.Budget);
            }
            if (status == 404 && gateway)
                return new LlmException("Nothing answered at that gateway address. Check the Base URL in Settings.", status);
            return new LlmException("HTTP " + status + ": " + Shorten(detail), status);
        }

        /// <summary>The wait a Retry-After header asks for, in words; null when it gives no number of seconds.</summary>
        private static string WaitText(string retryAfter)
        {
            int seconds;
            if (!int.TryParse(retryAfter, out seconds) || seconds <= 0) return null;
            if (seconds < 120) return "Try again in " + seconds + (seconds == 1 ? " second" : " seconds");
            return "Try again in " + (seconds + 59L) / 60 + " minutes";
        }

        /// <summary>Whether Settings shows a Base URL box for the provider of this name.</summary>
        private static bool HasAddressBox(string provider)
        {
            foreach (var p in Providers.All) if (p.Name == provider) return p.EditableUrl;
            return false;
        }

        /// <summary>
        /// Some servers report a failure inside a successful reply ({"error":...} and no answer). Throws it with the
        /// server's words.
        /// </summary>
        public static void ThrowIfErrorReply(string body, bool gateway, string key, string provider = null)
        {
            var o = JToken.Parse(body) as JObject;
            if (o == null || o["error"] == null || o["error"].Type == JTokenType.Null) return;
            var choices = o["choices"] as JArray;
            if (choices != null && choices.Count > 0) return;
            var detail = LlmHttp.Detail(body);
            var error = o["error"] as JObject;
            var code = error == null || error["code"] == null || error["code"].Type != JTokenType.Integer ? 0 : (int)error["code"];
            if (code >= 400 && code < 600) throw FromHttp(code, detail, gateway, key, provider);
            var who = gateway ? "The gateway" : provider ?? "Anthropic";
            throw new LlmException(who + " returned an error. " + Shorten(Scrub(detail, key)), 200, null, LlmFailure.Contract);
        }

        /// <summary>A redirect answer. It is never followed, so the key goes only to the address the owner typed.</summary>
        public static LlmException FromRedirect(int status)
        {
            return new LlmException("The address redirects. Change the Base URL in Settings to the final address.", status);
        }

        /// <summary>A failure with no HTTP response: DNS, connection, TLS, timeout.</summary>
        public static LlmException FromNetwork(WebException ex, bool gateway, string baseUrl, string provider = null)
        {
            // The connection opened and closed before the answer arrived. Which of the two statuses or an IOException reports
            // that depends on how far the reading got, so they all say the same thing.
            if (ex.Status == WebExceptionStatus.ReceiveFailure || ex.Status == WebExceptionStatus.ConnectionClosed)
                return Dropped(ex, gateway, baseUrl, provider);
            var where = gateway ? "the gateway" : provider ?? "Anthropic";
            string why;
            switch (ex.Status)
            {
                case WebExceptionStatus.NameResolutionFailure: why = "its name wasn't found (check the spelling of the address)"; break;
                case WebExceptionStatus.Timeout: why = "it didn't answer in time (check the address, your network or VPN, or raise the timeout in Settings)"; break;
                case WebExceptionStatus.SecureChannelFailure:
                case WebExceptionStatus.TrustFailure: why = "the secure (TLS) connection failed (its certificate may not be trusted, or the address needs http:// for a " + (gateway ? "gateway" : "server") + " on this computer)"; break;
                case WebExceptionStatus.ConnectFailure: why = "the connection was refused (check the address and port, and your network or VPN)"; break;
                default: why = ex.Message; break;
            }
            return new LlmException("Can't reach " + where + (string.IsNullOrEmpty(baseUrl) ? "" : " at " + baseUrl) + ": " + why + ".", 0, ex, LlmFailure.Network);
        }

        /// <summary>A 200 answer whose body isn't the JSON the provider promised (a proxy's HTML page, a garbled reply).</summary>
        public static LlmException FromMalformed(JsonException ex, bool gateway, string provider = null)
        {
            var who = gateway ? "The gateway" : provider ?? "Anthropic";
            return new LlmException(who + " sent back an answer that couldn't be read" + (gateway ? " (a proxy or firewall may be in the way; check the Base URL in Settings)" : "") + ". Try again.", 0, ex, LlmFailure.Contract);
        }

        /// <summary>The connection dropped while the answer was still arriving.</summary>
        public static LlmException FromDropped(IOException ex, bool gateway, string baseUrl, string provider = null)
        {
            return Dropped(ex, gateway, baseUrl, provider);
        }

        private static LlmException Dropped(Exception ex, bool gateway, string baseUrl, string provider)
        {
            var where = gateway ? "the gateway" : provider ?? "Anthropic";
            return new LlmException("The connection to " + where + (string.IsNullOrEmpty(baseUrl) ? "" : " at " + baseUrl) + " dropped before the answer finished. Check your network or VPN and try again.", 0, ex, LlmFailure.Network);
        }

        public static string Scrub(string text, string key)
        {
            return string.IsNullOrEmpty(key) || text == null ? text : text.Replace(key, "***");
        }

        private static string Shorten(string s)
        {
            s = (s ?? "").Trim();
            return s.Length > 300 ? s.Substring(0, 300) + "…" : s;
        }
    }
}
