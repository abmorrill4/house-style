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
        [InlineData("You recieve the update.", "You receive the update.")]
        [InlineData("The app is newer then the file.", "The app is newer than the file.")]
        [InlineData("You can opens the file.", "You can open the file.")]
        [InlineData("The setting can be find in the file.", "The setting can be found in the file.")]
        [InlineData("You cant save the file.", "You can't save the file.")]
        [InlineData("Press  Save and close the file ( the second one ).", "Press Save and close the file (the second one).")]
        [InlineData("Run the update than select the file.", "Run the update then select the file.")]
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

        // A word that names something in code is spelled as the code spells it.
        [Theory]
        [InlineData("The hasnt matcher checks for a missing key.")]
        [InlineData("The doesnt helper wraps a negated assertion.")]
        [InlineData("Set the isnt operator to negate a type test.")]
        [InlineData("The server reads the werent table at startup.")]
        [InlineData("The adn attribute holds the distinguished name.")]
        [InlineData("The lexer treats dont as a reserved word in legacy scripts.")]
        public void AWordThatNamesSomethingInCodeIsLeftAlone(string typed)
        {
            if (WindowsSpelling.Instance.IsWord("the", "en-US") != true) return;
            Assert.Empty(GrammarCheck.Of(typed, new GrammarContext { Spelling = WindowsSpelling.Instance, Language = "en-US", IsParagraph = true }));
        }

        // The same words used as words are still corrected.
        [Theory]
        [InlineData("The server doesnt start.")]
        [InlineData("The page isnt saved.")]
        [InlineData("You dont have a reserved word to use.")]
        public void TheSameWordsInASentenceAreCorrected(string typed)
        {
            if (WindowsSpelling.Instance.IsWord("the", "en-US") != true) return;
            Assert.NotEmpty(GrammarCheck.Of(typed, new GrammarContext { Spelling = WindowsSpelling.Instance, Language = "en-US", IsParagraph = true }));
        }

        [Fact]
        public void OnlyAWholeParagraphIsGivenItsEndMark()
        {
            const string typed = "Select Save and the app is ready to open";
            Assert.Equal(typed + ".", Corrected(typed, true));
            Assert.Equal(typed, Corrected(typed));
        }

        // A spell checker that knows every word but the ones a test names, so a check's own decision is what is tested.
        private sealed class AllWords : ISpelling
        {
            public bool? IsWord(string word, string language) { return !new[] { "serch", "linkifiers", "restic", "strace" }.Contains(word.ToLowerInvariant()); }
            public IList<string> Suggest(string word, string language) { return word == "serch" ? new[] { "search" } : new string[0]; }
        }

        private static string Checked(string text)
        {
            var found = GrammarCheck.Of(text, new GrammarContext { Spelling = new AllWords(), Language = "en-US", IsParagraph = true });
            foreach (var f in found.OrderByDescending(f => f.Start)) text = text.Remove(f.Start, f.Length).Insert(f.Start, f.Replacement);
            return text;
        }

        [Fact]
        public void EveryFindingHasALevelAndAMessage()
        {
            var found = GrammarCheck.Of("The the file are locked.", new GrammarContext { Spelling = new AllWords(), Language = "en-US" });
            Assert.NotEmpty(found);
            Assert.All(found, f => { Assert.False(string.IsNullOrEmpty(f.Message)); Assert.Contains(f.Level, new[] { "Error", "Warning" }); });
        }

        [Theory]
        [InlineData("The host must admits each user.", "The host must admit each user.")]
        [InlineData("The palette does not opened here.", "The palette does not open here.")]
        [InlineData("You can restoring the contact.", "You can restore the contact.")]
        [InlineData("The setting can be use by anyone.", "The setting can be used by anyone.")]
        [InlineData("After you have ran the command, restart.", "After you have run the command, restart.")]
        [InlineData("The files has a new name.", "The files have a new name.")]
        [InlineData("The link appear in the message.", "The link appears in the message.")]
        [InlineData("Restart so that its checked on each request.", "Restart so that it's checked on each request.")]
        [InlineData("Click you're profile picture.", "Click your profile picture.")]
        [InlineData("Wait until the file is to long to open.", "Wait until the file is too long to open.")]
        [InlineData("The change has no affect on the file.", "The change has no effect on the file.")]
        [InlineData("You might loose your settings.", "You might lose your settings.")]
        [InlineData("Type a word in the serch field.", "Type a word in the search field.")]
        [InlineData("The key can used by any client.", "The key can be used by any client.")]
        [InlineData("You can restored the contact.", "You can restore the contact.")]
        [InlineData("There are several reason why it fails.", "There are several reasons why it fails.")]
        [InlineData("Each boards is checked.", "Each board is checked.")]
        [InlineData("The form asks you to changing your code.", "The form asks you to change your code.")]
        [InlineData("You must be able access the content.", "You must be able to access the content.")]
        [InlineData("Choose one your personal files.", "Choose one of your personal files.")]
        public void AnErrorOfFormIsCorrected(string typed, string corrected)
        {
            Assert.Equal(corrected, Checked(typed));
        }

        [Theory]
        [InlineData("Can users sign in without a password?")]
        [InlineData("What you can do is restart the server.")]
        [InlineData("The file can be open in another app.")]
        [InlineData("Run restic and strace to find the file.")]
        [InlineData("Make sure that the user has access to the page.")]
        [InlineData("We recommend that each user have one account.")]
        [InlineData("The software and this guide are protected.")]
        [InlineData("The building block for anything is a widget.")]
        [InlineData("The number of files in the folder is shown.")]
        [InlineData("The following are some examples.")]
        [InlineData("You can use an image of your choosing.")]
        [InlineData("Press it down until it's secure.")]
        [InlineData("For ten or more people, then such a notice is sent.")]
        [InlineData("Click the ? icon to open help.")]
        [InlineData("Open the linkifiers page and select one.")]
        [InlineData("Set up Sales Sales work in the app.")]
        [InlineData("Both options are present.")]
        [InlineData("The name is present in the list.")]
        [InlineData("Each user must given a password.")]
        [InlineData("Open a settings page and select several user accounts.")]
        [InlineData("This steps through the code, and a password changes in the background.")]
        [InlineData("Restart prior to installing the update, or switch to using the new app.")]
        [InlineData("You need access to the server, and no one the wiser.")]
        [InlineData("It runs on an x64 device with an RJ45 port and an HTML5 player.")]
        [InlineData("The hub supplies 1.6 A of power.")]
        [InlineData("It is done.  Changes follow in the next release.")]
        public void WhatIsCorrectStays(string typed)
        {
            Assert.Equal(typed, Checked(typed));
        }

        [Theory]
        [InlineData("<p id='x'>Text</p>", true)]
        [InlineData("<div><p id='x'>Text</p><p>More</p></div>", true)]
        [InlineData("<li><p id='x'>Text</p></li>", false)]
        [InlineData("<td><div><p id='x'>Text</p></div></td>", false)]
        [InlineData("<div><p id='x'>Text</p>\n<pre>code</pre></div>", false)]
        [InlineData("<div><pre>code</pre><p id='x'>Text</p></div>", false)]
        [InlineData("<div><p id='x'>Text</p><ul><li>a</li></ul></div>", false)]
        public void OnlyRunningTextIsJudgedAsSentences(string markup, bool running)
        {
            var doc = new System.Xml.XmlDocument();
            doc.LoadXml("<body>" + markup + "</body>");
            Assert.Equal(running, GrammarCheck.IsRunningText((System.Xml.XmlElement)doc.SelectSingleNode("//*[@id='x']")));
        }

        [Theory]
        [InlineData("The table lists each light and its meaning.")]
        [InlineData("The test reflects the operation in its routing.")]
        public void ItsBeforeANounEndingInIngStays(string typed)
        {
            Assert.Equal(typed, Checked(typed));
        }

        [Theory]
        [InlineData("Use a tool, eg. a linter.", "Use a tool, e.g. a linter.")]
        [InlineData("Pick a format (ie: XML).", "Pick a format (i.e.: XML).")]
        [InlineData("It handles tabs, spaces, etc..", "It handles tabs, spaces, etc.")]
        [InlineData("Is this the tab?.", "Is this the tab?")]
        public void AbbreviationsAndMarksAreSetRight(string typed, string right)
        {
            Assert.Equal(right, Checked(typed));
        }

        [Theory]
        [InlineData("Wait... then open IE and etc.")]
        [InlineData("Open the file at ../config.")]
        public void EllipsesAndPathsStay(string typed)
        {
            Assert.Equal(typed, Checked(typed));
        }

        [Fact]
        public void TheTopicTellsAnAcronymsCapitals()
        {
            var written = GrammarCheck.Forms("The API is new. Call the API, not an Api.", new[] { "JWT" });
            Assert.Equal("API", written("api"));
            Assert.Equal("JWT", written("jwt"));
            Assert.Null(written("new"));
        }
    }
}
