using System;
using System.Collections.Generic;
using System.Linq;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using Xunit;

namespace FlareAI.Core.Tests
{
    public class GrammarCheckTests
    {
        private sealed class Words : ISpelling
        {
            private readonly HashSet<string> _known = new HashSet<string>(
                "select save the file app update account apple hour user receive open press page and settings is ready".Split(' '), StringComparer.OrdinalIgnoreCase);
            public bool? IsWord(string word, string language) { return _known.Contains(word); }
            public IList<string> Suggest(string word, string language)
            {
                return word == "recieve" ? new[] { "receive" } : word == "restic" ? new[] { "rustic" } : new string[0];
            }
        }

        private static string Corrected(string text, bool paragraph = false)
        {
            var found = GrammarCheck.Of(text, new GrammarContext { Spelling = new Words(), Language = "en-US", IsParagraph = paragraph });
            foreach (var f in found.OrderByDescending(f => f.Start)) text = text.Remove(f.Start, f.Length).Insert(f.Start, f.Replacement);
            return text;
        }

        [Theory]
        [InlineData("Select the the file.", "Select the file.")]
        [InlineData("Open a apple page.", "Open an apple page.")]
        [InlineData("Press an user page.", "Press a user page.")]
        [InlineData("Save the file .", "Save the file.")]
        [InlineData("Save the file,and open the page.", "Save the file, and open the page.")]
        [InlineData("Select Save. open the page.", "Select Save. Open the page.")]
        [InlineData("You recieve the update.", "You receive the update.")]
        [InlineData("The app is newer then the file.", "The app is newer than the file.")]
        [InlineData("You can opens the file.", "You can open the file.")]
        [InlineData("If you saves the file, it is ready.", "If you save the file, it is ready.")]
        [InlineData("The page are ready.", "The page is ready.")]
        [InlineData("The file that control the page is ready.", "The file that controls the page is ready.")]
        [InlineData("The setting can be find in the file.", "The setting can be found in the file.")]
        [InlineData("You cant save the file.", "You can't save the file.")]
        [InlineData("Press  Save and close the file ( the second one ).", "Press Save and close the file (the second one).")]
        [InlineData("Run the update than select the file.", "Run the update than select the file.")]
        [InlineData("Run the update, and than select the file.", "Run the update, and then select the file.")]
        public void AnErrorItIsSureOfIsCorrected(string typed, string corrected)
        {
            Assert.Equal(corrected, Corrected(typed));
        }

        [Theory]
        [InlineData("Press the button that that page has.")]
        [InlineData("Use restic for the file.")]
        [InlineData("Open the .htaccess file and the app.config file.")]
        [InlineData("Wait an hour and open the page.")]
        [InlineData("Select an HTTPS page.")]
        [InlineData("Can updates be saved in the file?")]
        [InlineData("The server and client are ready.")]
        [InlineData("The two are ready.")]
        [InlineData("Ask the user, and they will save the file for you.")]
        public void WhatItCannotTellApartIsLeftAlone(string typed)
        {
            Assert.Equal(typed, Corrected(typed));
        }

        [Fact]
        public void OnlyAWholeParagraphIsGivenItsEndMark()
        {
            const string typed = "Select Save and the app is ready to open";
            Assert.Equal(typed + ".", Corrected(typed, true));
            Assert.Equal(typed, Corrected(typed));
        }
    }
}
