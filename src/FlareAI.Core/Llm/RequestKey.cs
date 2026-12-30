using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FlareAI.Core.Llm
{
    /// <summary>
    /// Which answer a request asks for: a hash of its body as the client writes it (<see cref="ILlmClient.Wire"/>), so
    /// anything later added to a prompt or a body changes the key without anyone remembering to. Two parts of a body don't
    /// shape the answer and are left out: cache lifetimes, and the output ceiling (a cut-off answer is never saved).
    /// <para>
    /// A review's key is not made from the whole request sent. The call carries the rule packs of every unit in the check, so
    /// they share the provider's prompt cache. The key is made with the unit's own packs only
    /// (<see cref="Actions.ActionRunner.PrepareReview"/>), so a change to another section doesn't make this one look new.
    /// </para>
    /// <para>
    /// The route (direct or gateway) and the model name are in the key, the address is not. The gateway client asks for a
    /// named Claude version and the direct client sends the model name as written, so the name says which model is asked
    /// for, and moving or respelling an address doesn't pay for every review again.
    /// </para>
    /// </summary>
    public static class RequestKey
    {
        private static readonly string[] CacheFields = { "cache_control", "prompt_cache_breakpoint", "prompt_cache_options" };

        public static string Of(string wire)
        {
            var at = wire.IndexOf('\n');   // "route\nbody"
            JObject body;
            using (var reader = new JsonTextReader(new StringReader(wire.Substring(at + 1))) { DateParseHandling = DateParseHandling.None })
                body = JObject.Load(reader);
            body.Remove("max_tokens");
            body.Remove("max_completion_tokens");
            var config = body["generationConfig"] as JObject;
            if (config != null) config.Remove("maxOutputTokens");
            foreach (var p in body.Descendants().OfType<JProperty>().Where(p => CacheFields.Contains(p.Name)).ToList()) p.Remove();
            return Hash(wire.Substring(0, at + 1) + body.ToString(Formatting.None));
        }

        /// <summary>The first 128 bits of the text's SHA-256, in hex (short enough for a file name).</summary>
        public static string Hash(string text)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? "")), 0, 16).Replace("-", "").ToLowerInvariant();
        }
    }
}
