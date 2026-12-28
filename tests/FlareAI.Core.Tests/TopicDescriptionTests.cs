using System;
using System.Collections.Generic;
using System.Xml;
using FlareAI.Core.Editing;
using Xunit;

namespace FlareAI.Core.Tests
{
    public class TopicDescriptionTests
    {
        private static readonly Func<string, string> Value = n => n == "General.ProductName" ? "Acme Online Banking" : null;

        [Fact]
        public void LengthCountsVariablesAsTheirValues()
        {
            Assert.Equal("Sign in to Acme Online Banking.".Length, TopicDescription.Length("Sign in to [%=General.ProductName%].\r\n", Value));
        }

        [Theory]
        [InlineData("", "Type a description first.")]
        [InlineData("Select <b>Save</b>.", "Remove the tags or backticks from the description.")]
        [InlineData("Run `save`.", "Remove the tags or backticks from the description.")]
        [InlineData("Use [%=General.Nothing%].", "This project has no variable named General.Nothing.")]
        [InlineData("Balances < 10 in [%=General.ProductName%].", null)]
        public void Problems(string text, string expected)
        {
            Assert.Equal(expected, TopicDescription.Problem(text, Value));
        }

        [Theory]
        // By number, because an attribute can't hold half of a surrogate pair.
        [InlineData(0x0001)]
        [InlineData(0xD800)]
        [InlineData(0xDC00)]
        public void CharactersThatCannotBeSavedAreRefused(int character)
        {
            Assert.Equal("Remove the characters that can't be saved in a topic.", TopicDescription.Problem("Bad " + (char)character + " one.", Value));
        }

        [Fact]
        public void OnlyAVariableTheProjectHasIsStoredAsOne()
        {
            Assert.Equal("Use [System.Text] and [Heading.Title] in [%=General.ProductName%], [%=System.LongDate%].",
                         TopicDescription.Stored("Use [System.Text] and [Heading.Title] in [General.ProductName], [System.LongDate].", Value));
        }

        [Fact]
        public void ALongDescriptionIsAllowed()
        {
            Assert.Null(TopicDescription.Problem(new string('a', 300), Value));
        }

        [Fact]
        public void AValueSpelledOutBecomesTheVariableAgain()
        {
            var values = new Dictionary<string, string> { { "General.ProductName", "Acme Online Banking" }, { "General.Company", "Acme" } };
            Assert.Equal("[%=General.ProductName%] by [%=General.Company%]. Acmeville, Acme.com and [%=General.Company%].",
                         TopicDescription.UseVariables("Acme Online Banking by Acme. Acmeville, Acme.com and [%=General.Company%].", values, "Sign in."));
        }

        [Theory]
        [InlineData("Save", "Select Save to save your work.")]   // the topic types the word itself
        [InlineData("Alerts", "Turn on alerts.")]
        public void AnOrdinaryWordIsNotTakenForAVariable(string value, string typed)
        {
            var values = new Dictionary<string, string> { { "General.Feature", value } };
            Assert.Equal("Save your " + value + ".", TopicDescription.UseVariables("Save your " + value + ".", values, typed));
        }

        [Fact]
        public void AValueTwoVariablesShareStaysAsText()
        {
            var values = new Dictionary<string, string> { { "General.Product", "Acme" }, { "General.Company", "Acme" } };
            Assert.Equal("Sign in to Acme.", TopicDescription.UseVariables("Sign in to Acme.", values, ""));
        }

        [Fact]
        public void SystemVariablesAreAllowedAndNotCounted_HeadingVariablesAreRefused()
        {
            Assert.Null(TopicDescription.Problem("Updated [%=System.LongDate%].", Value));
            Assert.Equal("Updated .".Length, TopicDescription.Length("Updated [%=System.LongDate%].", Value));
            Assert.Equal("House Style can't use the heading variable Heading.Level1 in a description. Type the text instead.",
                         TopicDescription.Problem("About [%=Heading.Level1%].", Value));
        }

        [Fact]
        public void FindsOnlyTheDescriptionInTheHead()
        {
            var doc = new XmlDocument();
            doc.LoadXml("<html><head><meta name=\"keywords\" content=\"x\"/><meta name=\"Description\" content=\"Old\"/></head><body/></html>");
            Assert.Equal("Old", TopicDescription.Current(doc));
            doc.LoadXml("<html><head/><body><meta name=\"description\" content=\"no\"/></body></html>");
            Assert.Null(TopicDescription.Current(doc));
        }

        /// <summary>A new element's attributes set inside the operation are recorded on their own, and Redo then crashes Flare.</summary>
        [Fact]
        public void EveryNewElementIsMadeBeforeTheOperation()
        {
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".htm");
            System.IO.File.WriteAllText(path, "<html><head><meta name=\"description\" content=\"Old\"/><meta name=\"description\" content=\"Extra\"/></head><body><p>a</p></body></html>");
            try
            {
                var doc = new FakeDocumentAdapter(path, true);
                var before = TopicDescription.Snapshot(doc.Document);
                TopicDescription.Write(doc, "New.", "op");                                  // replaces one and removes one
                TopicDescription.PutBack(doc, before, "op");                                // inserts both again
                TopicDescription.PutBack(doc, TopicDescription.Snapshot(new XmlDocument()), "op");
                TopicDescription.Write(doc, "Added.", "op");                                // adds the first one
                Assert.Equal("Added.", TopicDescription.Current(doc.Document));
                Assert.NotEmpty(doc.AddedByDescriptionChanges);
                Assert.All(doc.AddedByDescriptionChanges, type => Assert.Equal(XmlNodeType.Element, type));
            }
            finally { System.IO.File.Delete(path); }
        }
    }
}
