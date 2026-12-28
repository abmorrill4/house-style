using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Flare.UI;
using Xunit;

namespace FlareAI.Flare.Tests
{
    /// <summary>Fix Grammar's suggestions in the result window.</summary>
    [Collection("Panes")]
    public class SuggestionListTests
    {
        private static Suggestion Of(string was, string now, string reason)
        {
            return new Suggestion
            {
                Edits = new List<TextEdit>(), Reason = reason,
                Context = new List<DiffSegment>
                {
                    new DiffSegment { Kind = DiffKind.Same, Text = "Open the " }, new DiffSegment { Kind = DiffKind.Deleted, Text = was },
                    new DiffSegment { Kind = DiffKind.Inserted, Text = now }, new DiffSegment { Kind = DiffKind.Same, Text = " menu." }
                }
            };
        }

        private static IEnumerable<Control> All(Control root)
        {
            return root.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(All(c)));
        }

        private static void Click(Button b)
        {
            typeof(Control).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(b, new object[] { EventArgs.Empty });
        }

        /// <summary>The body runs in a method of its own, so no control type is loaded before the thread is on the tests' desktop.</summary>
        private static void Sta(Action body)
        {
            Exception error = null;
            var t = new Thread(() => { UiThread.Enter(); try { body(); } catch (Exception ex) { error = ex; } });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (error != null) throw new Exception(error.ToString(), error);
        }

        [Fact]
        public void EachRowShowsItsChangeAndReason_AndIsDoneWithOneClick()
        {
            Sta(Rows);
        }

        private static void Rows()
        {
            var suggestions = new List<Suggestion> { Of("file", "File", "First reason."), Of("edit", "Edit", "Second reason.") };
            using (var form = new Form())
            using (var list = new SuggestionList { Width = 500, Height = 300 })
            {
                form.Controls.Add(list);
                var made = new List<Suggestion>();
                var ignored = new List<Suggestion>();
                list.ChangeClicked += made.Add;
                list.IgnoreClicked += ignored.Add;
                list.Fill(suggestions);

                var boxes = All(list).OfType<RichTextBox>().ToList();
                Assert.Equal(new[] { "Open the fileFile menu.", "Open the editEdit menu." }, boxes.Select(b => b.Text).ToArray());
                Assert.Contains(All(list).OfType<Label>(), l => l.Text == "First reason.");
                var buttons = All(list).OfType<Button>().ToList();
                Assert.Equal(new[] { "Change", "Ignore", "Change", "Ignore" }, buttons.Select(b => b.Text).ToArray());
                Assert.Equal("Change, suggestion 2 of 2", buttons[2].AccessibleName);

                Click(buttons[0]);
                Click(buttons[3]);
                Assert.Same(suggestions[0], Assert.Single(made));
                Assert.Same(suggestions[1], Assert.Single(ignored));

                list.Fill(new List<Suggestion> { suggestions[1] });
                Assert.Equal("Open the editEdit menu.", Assert.Single(All(list).OfType<RichTextBox>()).Text);
                list.Fill(new List<Suggestion>());
                Assert.Empty(All(list).OfType<Button>());
                Assert.Contains(All(list).OfType<Label>(), l => l.Text == "No suggestions left.");
            }
        }
    }
}
