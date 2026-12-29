using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace FlareAI.Core.Nlp
{
    /// <summary>The classes a word can have, a small set of the Penn tags.</summary>
    [Flags]
    public enum Pos
    {
        None = 0, NN = 1, NNS = 2, VB = 4, VBZ = 8, VBD = 16, VBN = 32, VBG = 64, JJ = 128, RB = 256, MD = 512, DT = 1024,
        PRP = 2048, PRPS = 4096, IN = 8192, TO = 16384, CC = 32768, WH = 65536, EX = 131072, NUM = 262144, PUNCT = 524288, END = 1048576,
        Verb = VB | VBZ | VBD | VBN | VBG, Noun = NN | NNS
    }

    /// <summary>Word forms: which classes a word can have, and the forms of each verb and noun. Built by tools/lexicon.</summary>
    public static class Lexicon
    {
        public sealed class Verb
        {
            public string Base, Past, Participle, Gerund, Third;
        }

        private static readonly Dictionary<string, Verb> Bases = new Dictionary<string, Verb>(StringComparer.Ordinal),
            Forms = new Dictionary<string, Verb>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> Plurals = new Dictionary<string, string>(StringComparer.Ordinal),
            Singulars = new Dictionary<string, string>(StringComparer.Ordinal), Classes = new Dictionary<string, string>(StringComparer.Ordinal);

        static Lexicon()
        {
            using (var stream = typeof(Lexicon).Assembly.GetManifestResourceStream("FlareAI.Core.Nlp.lexicon.txt.gz"))
            using (var unzipped = new GZipStream(stream, CompressionMode.Decompress))
            using (var reader = new StreamReader(unzipped))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    var f = line.Split('\t');
                    if (f[0] == "V")
                    {
                        var v = new Verb { Base = f[1], Past = f[2], Participle = f[3], Gerund = f[4], Third = f[5] };
                        Bases[v.Base] = v;
                        foreach (var form in new[] { v.Past, v.Participle, v.Gerund, v.Third })
                            if (form != v.Base && !Forms.ContainsKey(form)) Forms[form] = v;
                    }
                    else if (f[0] == "N")
                    {
                        Plurals[f[1]] = f[2];
                        if (f[1] != f[2] && !Singulars.ContainsKey(f[2])) Singulars[f[2]] = f[1];
                    }
                    else Classes[f[1]] = f[2];
                }
            }
        }

        /// <summary>The verb a word is a form of, its base included, or null.</summary>
        public static Verb VerbOf(string low)
        {
            Verb v;
            if (low == "are" || low == "am" || low == "were") return Bases.TryGetValue("be", out v) ? v : null;
            // An inflection wins over a like-spelled base: "found" is far more often the past of "find".
            return Forms.TryGetValue(low, out v) || Bases.TryGetValue(low, out v) ? v : null;
        }

        public static bool IsBase(string low) { return Bases.ContainsKey(low); }
        public static bool IsPlural(string low) { return Singulars.ContainsKey(low); }
        public static bool IsSingular(string low) { return Plurals.ContainsKey(low); }

        /// <summary>Every class a word can have, and the one it has most often. None for a word the lexicon lacks.</summary>
        public static Pos Of(string low, out Pos usual)
        {
            usual = Pos.None;
            var all = Pos.None;
            string classes;
            Classes.TryGetValue(low, out classes);
            Verb v;
            var inflected = Forms.TryGetValue(low, out v);
            if (inflected)
            {
                if (low == v.Third) all |= Pos.VBZ;
                if (low == v.Past) all |= Pos.VBD;
                if (low == v.Participle) all |= Pos.VBN;
                if (low == v.Gerund) all |= Pos.VBG;
            }
            if (Bases.ContainsKey(low)) all |= Pos.VB;
            var plural = Singulars.ContainsKey(low);
            if (plural) all |= Pos.NNS;
            foreach (var c in classes ?? "")
            {
                var add = c == 'n' ? (plural ? Pos.None : Pos.NN) : c == 'a' ? Pos.JJ : c == 'r' ? Pos.RB : inflected || Bases.ContainsKey(low) ? Pos.None : Pos.VB;
                if (usual == Pos.None)
                    usual = c == 'n' ? (plural ? Pos.NNS : Pos.NN) : c == 'a' ? Pos.JJ : c == 'r' ? Pos.RB : Pos.VB;
                all |= add;
            }
            // A form that ends like an inflection is that before it is what the word list calls it.
            if (plural) usual = Pos.NNS;
            else if (inflected && !Bases.ContainsKey(low))
                usual = (all & Pos.VBZ) != 0 ? Pos.VBZ : (all & Pos.VBG) != 0 ? Pos.VBG : (all & Pos.VBN) != 0 ? Pos.VBN : (all & Pos.VBD) != 0 ? Pos.VBD : usual;
            if ((all & usual) == 0) usual = (Pos)((int)all & -(int)all);
            return all;
        }
    }
}
