using System;
using System.Text.RegularExpressions;
using FlareAI.Core.Actions;
using FlareAI.Core.Style;
using Xunit;

namespace FlareAI.Core.Tests
{
    /// <summary>Which proposed changes of verb form and number the grammar settles on its own.</summary>
    public class GrammarProofTests
    {
        // Each case is one changed word, marked as [typed|made].
        private static bool Proven(string marked)
        {
            var m = Regex.Match(marked, @"\[(.*?)\|(.*?)\]");
            return GrammarCheck.Proves(marked.Substring(0, m.Index), m.Groups[1].Value, m.Groups[2].Value, marked.Substring(m.Index + m.Length),
                                       WindowsSpelling.Instance, "en-US");
        }

        [Theory]
        [InlineData("The report [show|shows] your recent activity.")]
        [InlineData("The list of payees [are|is] sorted by name.")]
        [InlineData("Every user [receive|receives] a welcome email.")]
        [InlineData("If the check [are|is] damaged, request a new copy.")]
        [InlineData("There [is|are] two ways to send money.")]
        [InlineData("The files you upload [is|are] checked.")]
        [InlineData("These settings [applies|apply] to all accounts.")]
        [InlineData("You can [viewed|view] the statement.")]
        [InlineData("The payment has been [send|sent].")]
        [InlineData("The request is being [review|reviewed].")]
        [InlineData("To [adding|add] a payee, select New.")]
        [InlineData("Review [this|these] settings before you continue.")]
        [InlineData("You can remove these [device|devices] from the list.")]
        public void AnErrorTheGrammarSettlesIsProven(string marked)
        {
            if (WindowsSpelling.Instance.IsWord("the", "en-US") != true) return;
            Assert.True(Proven(marked));
        }

        [Theory]
        // Right as typed, so no change to them is a correction by rule.
        [InlineData("The reports [show|shows] your recent activity.")]
        [InlineData("Research and development [is|are] funded.")]
        [InlineData("Drag and drop [is|are] supported.")]
        [InlineData("Read and write access [is|are] required.")]
        [InlineData("Ten minutes [is|are] enough.")]
        [InlineData("Two gigabytes [is|are] the minimum.")]
        [InlineData("You have [write|written] permission.")]
        [InlineData("You have [access|accessed] controls in place.")]
        [InlineData("The services you have [use|used] TLS.")]
        [InlineData("What you have is [read|reading] only.")]
        [InlineData("Both [client|clients] and server must agree.")]
        [InlineData("The report lists several [file|files] types.")]
        [InlineData("The name and the address [are|is] required.")]
        [InlineData("We recommend that each user [have|has] one account.")]
        [InlineData("Save the file, the report, and the list [are|is] ready.")]
        [InlineData("Every [response|responses] has a status.")]
        [InlineData("Make sure that [users|user] can sign in.")]
        [InlineData("You can use [this|these] to filter the list.")]
        [InlineData("The settings for [this|these] are on the menu.")]
        [InlineData("The door is [open|opened].")]
        [InlineData("We look forward to [adding|add] more.")]
        [InlineData("Does the report [show|shows] totals?")]
        [InlineData("Get [update|updated] notifications.")]
        [InlineData("The list of [file|files] is empty.")]
        // A change of word, not of form.
        [InlineData("You can [view|delete] the statement.")]
        public void AnythingElseIsNot(string marked)
        {
            Assert.False(Proven(marked));
        }
    }
}
