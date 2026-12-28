using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using FlareAI.Core.Actions;
using FlareAI.Core.Editing;
using FlareAI.Core.Style;
using Xunit;
using Xunit.Abstractions;

namespace FlareAI.Core.Tests
{
    /// <summary>
    /// Fix Grammar writes only corrections: punctuation and spacing, capitals, spelling, another form of the same word, a
    /// doubled word, a missing article. Everything else is left to the writer.
    /// </summary>
    public class CorrectionGuardTests
    {
        private readonly ITestOutputHelper _out;

        public CorrectionGuardTests(ITestOutputHelper output) { _out = output; }

        private static readonly Lazy<ICollection<string>> Words = new Lazy<ICollection<string>>(() =>
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "styleguide"))) dir = dir.Parent;
            var guide = Path.Combine(dir.FullName, "styleguide");
            return new StyleEngine(new[] { guide }, guide).BundledWords();
        });

        /// <summary>What Fix Grammar writes when the model answers <paramref name="after"/>.</summary>
        private static string Written(string before, string after, bool marked = false, string topic = null, ISpelling spelling = null)
        {
            var context = new CorrectionContext(Words.Value, null, topic ?? before, marked, spelling ?? WindowsSpelling.Instance);
            if (MeaningGuard.Check(before, after, false, "x", true, null, context) == null) return after;
            List<string> reasons;
            var rest = MeaningGuard.WithoutHeld(before, after, "x", null, out reasons, context);
            if (rest != before) Assert.NotEmpty(reasons);
            return rest;
        }

        [Theory]
        [InlineData("Nobody can open the file.", "Everybody can open the file.")]
        [InlineData("Enable the option.", "Disable the option.")]
        [InlineData("The account is unlocked.", "The account is locked.")]
        [InlineData("The account is locked.", "The account is unlocked.")]
        [InlineData("Turn the service on.", "Turn the service off.")]
        [InlineData("Start the trial.", "Start the trail.")]
        [InlineData("The server is down.", "The server was down.")]
        [InlineData("You have access.", "You had access.")]
        [InlineData("They do the setup.", "They did the setup.")]
        [InlineData("It is faster.", "It is fast.")]
        [InlineData("The file locked.", "The file is locked.")]
        [InlineData("Select the file and folder.", "Select the file folder.")]
        [InlineData("Copy the files folders.", "Copy the files and folders.")]
        [InlineData("Open it.", "Open it or close it.")]
        [InlineData("Restart the server.", "Do not restart the server.")]
        [InlineData("There are two files.", "They are two files.")]
        [InlineData("Open the settings.", "Open the setting s.")]
        [InlineData("Select Save to finish.", "Select Delete to finish.")]
        [InlineData("The file is 5 MB.", "The file is 5 GB.")]
        [InlineData("The file is 5MB.", "The file is 5GB.")]
        [InlineData("The offset is -5 degrees.", "The offset is 5 degrees.")]
        [InlineData("Set the value to 50%.", "Set the value to 50.")]
        [InlineData("Back up before you update.", "Back up after you update.")]
        [InlineData("Press Ctrl and click.", "Press Ctrl or click.")]
        [InlineData("Press Ctrl or click.", "Press Ctrl and click.")]
        [InlineData("Save the file, then close the window.", "Save the file.")]
        [InlineData("Wait 5 seconds 10 times.", "Wait 10 seconds 5 times.")]
        [InlineData("Do not delete the files you need.", "Do delete the files you do not need.")]
        [InlineData("It is nto safe to remove.", "It is safe to remove.")]
        [InlineData("This isn`t safe.", "This is safe.")]
        [InlineData("This isnt safe.", "This is safe.")]
        [InlineData("This isn’t safe.", "This is safe.")]
        [InlineData("This is safe.", "This isn't safe.")]
        [InlineData("The list includes the admin.", "The list excludes the admin.")]
        [InlineData("The value is valid.", "The value is invalid.")]
        [InlineData("The frequency is 2 GHz.", "The frequency is 2 MHz.")]
        [InlineData("Enter x > 5.", "Enter x < 5.")]
        [InlineData("The price is $5.", "The price is 5.")]
        public void AChangeOfMeaningIsHeld(string before, string after)
        {
            Assert.Equal(before, Written(before, after));
        }

        [Theory]
        [InlineData("Save", "Delete")]
        [InlineData("Open the settings", "Open the settings page")]
        [InlineData("the the report", "the report")]
        [InlineData("Open report", "Open the report")]
        public void InLinkOrBoldTextNoWordIsAddedRemovedOrSwapped(string before, string after)
        {
            Assert.Equal(before, Written(before, after, true));
        }

        [Theory]
        // Spelling
        [InlineData("Open teh file.", "Open the file.")]
        [InlineData("You will recieve a message.", "You will receive a message.")]
        [InlineData("Keep them seperate.", "Keep them separate.")]
        [InlineData("Enter your adress.", "Enter your address.")]
        [InlineData("An error occured.", "An error occurred.")]
        [InlineData("Wait untill it stops.", "Wait until it stops.")]
        [InlineData("Choose wich one to open.", "Choose which one to open.")]
        [InlineData("Save thier changes.", "Save their changes.")]
        [InlineData("This definately works.", "This definitely works.")]
        [InlineData("Set up the enviroment.", "Set up the environment.")]
        [InlineData("The upload was sucessful.", "The upload was successful.")]
        [InlineData("Change the passwrod.", "Change the password.")]
        [InlineData("Read the documnet.", "Read the document.")]
        [InlineData("Select the folowing option.", "Select the following option.")]
        [InlineData("It is neccessary.", "It is necessary.")]
        [InlineData("Check your calender.", "Check your calendar.")]
        // Capitals
        [InlineData("select the file menu.", "Select the File menu.")]
        [InlineData("Open the settings in windows.", "Open the settings in Windows.")]
        [InlineData("i agree.", "I agree.")]
        [InlineData("Press enter to continue.", "Press Enter to continue.")]
        [InlineData("Use the rest API.", "Use the REST API.")]
        [InlineData("click OK. the window closes.", "Click OK. The window closes.")]
        // Punctuation and spacing
        [InlineData("Save the file it closes.", "Save the file. It closes.")]
        [InlineData("Save the file, it closes.", "Save the file; it closes.")]
        [InlineData("Select OK the window closes.", "Select OK. The window closes.")]
        [InlineData("After you save close the window.", "After you save, close the window.")]
        [InlineData("Click Save", "Click Save.")]
        [InlineData("Open  the file.", "Open the file.")]
        [InlineData("Open the file .", "Open the file.")]
        [InlineData("Open the file,then save it.", "Open the file, then save it.")]
        [InlineData("The users files are kept.", "The user's files are kept.")]
        [InlineData("You cant undo this.", "You can't undo this.")]
        [InlineData("It dosent open.", "It doesn't open.")]
        [InlineData("Its ready.", "It's ready.")]
        [InlineData("Send an email.", "Send an e-mail.")]
        [InlineData("There are alot of files.", "There are a lot of files.")]
        [InlineData("Enter up to 1000 rows.", "Enter up to 1,000 rows.")]
        [InlineData("Wait twentyfive seconds.", "Wait twenty-five seconds.")]
        // Agreement and forms
        [InlineData("The files is ready.", "The files are ready.")]
        [InlineData("The user have access.", "The user has access.")]
        [InlineData("He do the setup.", "He does the setup.")]
        [InlineData("The system save your work.", "The system saves your work.")]
        [InlineData("The files is not save.", "The files are not saved.")]
        [InlineData("You can opens it.", "You can open it.")]
        [InlineData("After install it, restart.", "After installing it, restart.")]
        [InlineData("These report is old.", "This report is old.")]
        [InlineData("The list of file is empty.", "The list of files is empty.")]
        [InlineData("The page were loaded.", "The page was loaded.")]
        [InlineData("Its the user who you call.", "It's the user whom you call.")]
        [InlineData("Click Save to stores youre changes.", "Click Save to store your changes.")]
        [InlineData("Restart youre computer.", "Restart your computer.")]
        [InlineData("It is connected proper.", "It is connected properly.")]
        [InlineData("It opens quick.", "It opens quickly.")]
        [InlineData("You need restart it.", "You need to restart it.")]
        [InlineData("Open the list files.", "Open the list of files.")]
        [InlineData("Make sure the cable fits.", "Make sure that the cable fits.")]
        [InlineData("Do not loose the key.", "Do not lose the key.")]
        [InlineData("Open it's settings.", "Open its settings.")]
        [InlineData("Check there account.", "Check their account.")]
        [InlineData("Your ready to start.", "You're ready to start.")]
        [InlineData("It is larger then 5.", "It is larger than 5.")]
        [InlineData("It is to large.", "It is too large.")]
        [InlineData("This does not effect the file.", "This does not affect the file.")]
        // Doubled words and articles
        [InlineData("Open the the file.", "Open the file.")]
        [InlineData("Wait 10 10 seconds.", "Wait 10 seconds.")]
        [InlineData("Do not not restart.", "Do not restart.")]
        [InlineData("Click Save to to continue.", "Click Save to continue.")]
        [InlineData("Open file menu.", "Open the file menu.")]
        [InlineData("You get error.", "You get an error.")]
        [InlineData("This is a option.", "This is an option.")]
        [InlineData("It creates an report.", "It creates a report.")]
        [InlineData("Add user to the group.", "Add a user to the group.")]
        public void AGenuineCorrectionPasses(string before, string after)
        {
            Assert.Equal(after, Written(before, after));
        }

        private sealed class Fake : ISpelling
        {
            private readonly string[] _words;
            public Fake(params string[] words) { _words = words; }
            public string Language;
            public bool? IsWord(string word, string language)
            {
                Language = language;
                return _words.Contains(word, StringComparer.OrdinalIgnoreCase);
            }
        }

        [Fact]
        public void TheDictionaryTellsAMisspellingFromAnotherWord()
        {
            var fake = new Fake("start", "the", "trial", "trail", "a", "lot", "settings", "setting", "s", "alto");
            Assert.Equal("Start the trial.", Written("Start the trial.", "Start the trail.", false, null, fake));
            Assert.Equal("Start the trail.", Written("Start the trall.", "Start the trail.", false, null, fake));
            Assert.Equal("a lot", Written("alot", "a lot", false, null, fake));
            Assert.Equal("alto", Written("alto", "a lto", false, null, fake));
            Assert.Equal("settings", Written("settings", "setting s", false, null, fake));
            Assert.Equal("en-US", fake.Language);
        }

        private sealed class NoDictionary : ISpelling { public bool? IsWord(string word, string language) { return null; } }

        [Fact]
        public void WithoutADictionaryTheGuideAndTheTopicDecide()
        {
            // Neither word is one the guide uses, so the topic is the evidence.
            const string topic = "Grate the old key. A great cable. Never grate it.";
            Assert.Equal("Grate the old key.", Written("Grate the old key.", "Great the old key.", false, topic, new NoDictionary()));
        }

        private static IEnumerable<string[]> Table(string name)
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src"))) dir = dir.Parent;
            var file = Path.Combine(dir.FullName, @"src\FlareAI.Core\Actions\correction-words.json");
            return Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(file))[name].Select(p => new[] { (string)p[0], (string)p[1] });
        }

        [Fact]
        public void EveryListedPairPassesBothWays()
        {
            var held = new List<string>();
            foreach (var p in Table("confused").Concat(Table("confusedWithEndings")))
                foreach (var way in new[] { p, new[] { p[1], p[0] } })
                {
                    string before = "We saw " + way[0] + " here.", after = "We saw " + way[1] + " here.";
                    if (Written(before, after) != after) held.Add(way[0] + " > " + way[1]);
                }
            foreach (var p in Table("splits"))
            {
                if (Written("We " + p[0] + " here.", "We " + p[1] + " here.") != "We " + p[1] + " here.") held.Add(p[0] + " > " + p[1]);
                if (Written("We " + p[1] + " here.", "We " + p[0] + " here.") != "We " + p[0] + " here.") held.Add(p[1] + " > " + p[0]);
            }
            Assert.Equal(new List<string>(), held);
        }

        [Fact]
        public void ListedLyPairsAreHeldBothWays()
        {
            foreach (var p in Table("lyChangesMeaning"))
            {
                Assert.Equal("We work " + p[0] + " here.", Written("We work " + p[0] + " here.", "We work " + p[1] + " here."));
                Assert.Equal("We work " + p[1] + " here.", Written("We work " + p[1] + " here.", "We work " + p[0] + " here."));
            }
        }

        [Theory]
        [InlineData("Fill in the form.", "Fill in the forum.")]
        [InlineData("It is above the line.", "It is about the line.")]
        [InlineData("Select then.", "Select them.")]
        [InlineData("It is quite.", "It is quit.")]
        [InlineData("They lead it.", "They leap it.")]
        [InlineData("Turn it off.", "Turn it on.")]
        [InlineData("It is one of them.", "It is one on them.")]
        [InlineData("Save before closing.", "Save after closing.")]
        [InlineData("Enable it.", "Disable it.")]
        [InlineData("Select one and two.", "Select one or two.")]
        [InlineData("Make a workaround.", "Make a work around.")]
        [InlineData("Use this than.", "Use this that.")]
        [InlineData("They send it.", "They sent it.")]
        [InlineData("The page opens.", "The page opened.")]
        [InlineData("The page opened.", "The page opens.")]
        [InlineData("Users open the file.", "Users opened the file.")]
        [InlineData("The file is deleting.", "The file is deleted.")]
        [InlineData("You must to restart.", "You must restart.")]
        public void NearNeighboursAndTenseAreHeld(string before, string after)
        {
            Assert.Equal(before, Written(before, after));
        }

        [Theory]
        [InlineData("This option is disable by default.", "This option is disabled by default.")]
        [InlineData("The window will closed.", "The window will close.")]
        [InlineData("If you don't saved it.", "If you don't save it.")]
        public void AVerbFormAfterAHelpingWordPasses(string before, string after)
        {
            Assert.Equal(after, Written(before, after));
        }

        /// <summary>How often a writer is left to make a change by hand, over hand-written sloppy paragraphs (correction-pairs.txt).</summary>
        [Fact]
        public void MostCorrectionsInSloppyParagraphsAreMade()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "tests"))) dir = dir.Parent;
            var pairs = File.ReadAllLines(Path.Combine(dir.FullName, @"tests\FlareAI.Core.Tests\correction-pairs.txt"))
                            .Where(l => !l.StartsWith("#") && l.Contains(" => ")).Select(l => l.Split(new[] { " => " }, StringSplitOptions.None)).ToList();
            Assert.True(pairs.Count >= 40);
            if (WindowsSpelling.Instance.IsWord("file", "en-US") == null) return;
            int changes = 0, held = 0, whole = 0;
            foreach (var p in pairs)
            {
                var written = Written(p[0], p[1]);
                changes += Count(p[0], p[1]);
                var left = Count(written, p[1]);
                held += left;
                if (left == 0) whole++;
                else _out.WriteLine(p[0] + "\n  wrote  " + written + "\n  wanted " + p[1]);
            }
            _out.WriteLine(held + " of " + changes + " changes held; " + whole + " of " + pairs.Count + " paragraphs corrected in full.");
            Assert.True(held * 100 <= changes * 10, held + " of " + changes + " held");
        }

        private static int Count(string a, string b) { return WordDiff.Chunks(WordDiff.Tokens(a), WordDiff.Tokens(b)).Count; }

        [Fact]
        public void PlanningARunNeverThrows()
        {
            var bits = new[] { "and", "or", "the", "a", "then", " ", " ", " ", ",", ";", ".", "-", "(", ")", "\u00A0" };
            var random = new Random(586);
            Func<string> text = () => string.Concat(Enumerable.Range(0, random.Next(0, 8)).Select(i => bits[random.Next(bits.Length)]).ToArray());
            for (var i = 0; i < 20000; i++)
            {
                var before = text();
                var after = text();
                if (before.Trim().Length == 0) continue;
                var doc = new XmlDocument { PreserveWhitespace = true };
                doc.LoadXml("<body><p><b>A</b><i/></p></body>");
                var p = doc.DocumentElement.FirstChild;
                var run = doc.CreateTextNode(before);
                p.InsertBefore(run, p.LastChild);
                var edits = new List<StyleFinding>();
                try
                {
                    if (!WordDiff.PlanRun(run, after, p, edits)) continue;
                    string was, now;
                    WordDiff.WithoutStartChange(before, after, out was, out now);
                }
                catch (Exception ex) { Assert.True(false, "\"" + before + "\" to \"" + after + "\": " + ex.Message); }
                // What the edits take out and put in accounts for every character that differs.
                Func<string, int> marks = s => s.Count(c => !char.IsWhiteSpace(c));
                Assert.True(marks(before) - edits.Sum(e => marks(e.Excerpt)) + edits.Sum(e => marks(e.Replacement)) == marks(after),
                            "\"" + before + "\" to \"" + after + "\"");
            }
        }
    }
}
