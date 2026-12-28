using System;

namespace FlareAI.Bench.Grammar
{
    internal static class Variants
    {
        public static Variant Named(string name)
        {
            if (name == "product") return Variant.Product;
            throw new ArgumentException("No variant named " + name + ".");
        }
    }
}
