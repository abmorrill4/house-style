using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace FlareAI.Core.Actions
{
    /// <summary>A spelling dictionary on this computer. Nothing is sent anywhere.</summary>
    public interface ISpelling
    {
        /// <summary>Whether the word is spelled correctly, or null when there is no dictionary for the language.</summary>
        bool? IsWord(string word, string language);

        /// <summary>What the dictionary offers for a misspelled word, best first; empty when there is no dictionary.</summary>
        IList<string> Suggest(string word, string language);
    }

    /// <summary>The spell checker that ships with Windows 8 and later.</summary>
    public sealed class WindowsSpelling : ISpelling
    {
        public static readonly WindowsSpelling Instance = new WindowsSpelling();

        // COM objects stay on the thread that made them.
        [ThreadStatic] private static Dictionary<string, ISpellChecker> _checkers;

        private static ISpellChecker Checker(string language)
        {
            if (_checkers == null) _checkers = new Dictionary<string, ISpellChecker>(StringComparer.OrdinalIgnoreCase);
            ISpellChecker checker;
            if (!_checkers.TryGetValue(language, out checker))
            {
                var factory = (ISpellCheckerFactory)new SpellCheckerFactory();
                checker = factory.IsSupported(language) ? factory.CreateSpellChecker(language) : null;
                _checkers[language] = checker;
            }
            return checker;
        }

        public IList<string> Suggest(string word, string language)
        {
            var found = new List<string>();
            try
            {
                var checker = Checker(language);
                if (checker == null) return found;
                var list = checker.Suggest(word);
                var one = new string[1];
                while (list.Next(1, one, IntPtr.Zero) == 0) found.Add(one[0]);
            }
            catch (Exception ex) { Diagnostics.Log("spell checker: " + ex.GetType().Name); }
            return found;
        }

        public bool? IsWord(string word, string language)
        {
            try
            {
                var checker = Checker(language);
                if (checker == null) return null;
                object error;
                return checker.Check(word).Next(out error) != 0;   // S_FALSE: no errors
            }
            catch (Exception ex)
            {
                Diagnostics.Log("spell checker: " + ex.GetType().Name);
                return null;
            }
        }

        [ComImport, Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC")]
        private class SpellCheckerFactory { }

        [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISpellCheckerFactory
        {
            [return: MarshalAs(UnmanagedType.IUnknown)] object SupportedLanguages();
            [return: MarshalAs(UnmanagedType.Bool)] bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
            ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
        }

        [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISpellChecker
        {
            [return: MarshalAs(UnmanagedType.LPWStr)] string LanguageTag();
            IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
            IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
        }

        [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IEnumSpellingError
        {
            [PreserveSig] int Next([MarshalAs(UnmanagedType.IUnknown)] out object error);
        }
    }
}
