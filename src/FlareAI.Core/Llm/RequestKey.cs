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
    /// Which answer a request asks for: a hash of the request as it goes on the wire (<see cref="ILlmClient.Wire"/>), so
    /// anything later added to a prompt or a body changes the key without anyone remembering to. Two parts of a body don't
    /// shape the answer and are left out: cache lifetimes, and the output ceiling (a cut-off answer is never saved).
    /// </summary>
    public static class RequestKey
    {
        public static string Of(string wire)
        {
            var at = wire.IndexOf('\n');   // "route\nbody"
            JObject body;
            using (var reader = new JsonTextReader(new StringReader(wire.Substring(at + 1))) { DateParseHandling = DateParseHandling.None })
                body = JObject.Load(reader);
            body.Remove("max_tokens");
            foreach (var p in body.Descendants().OfType<JProperty>().Where(p => p.Name == "cache_control").ToList()) p.Remove();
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
