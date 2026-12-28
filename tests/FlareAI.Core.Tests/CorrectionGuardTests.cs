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

        /// <summary>What Fix Grammar writes when the model answers <paramref name="after"/>.</summary>
        private static string Written(string before, string after, bool marked = false, string topic = null, ISpelling spelling = null)
        {
            var context = new CorrectionContext(null, topic ?? before, marked, spelling ?? WindowsSpelling.Instance);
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
        [InlineData("Open the settings in windows.", "Open the settings in Windows.")]
        [InlineData("Press enter to continue.", "Press Enter to continue.")]
        [InlineData("Select OK the window closes.", "Select OK. The window closes.")]
        [InlineData("Send an email.", "Send an e-mail.")]
        [InlineData("Wait twentyfive seconds.", "Wait twenty-five seconds.")]
        [InlineData("Select the file menu.", "Select the File menu.")]
        [InlineData("Check x != y here.", "Check x = y here.")]
        [InlineData("Run it if !ready now.", "Run it if ready now.")]
        [InlineData("Pass --force to it.", "Pass -force to it.")]
        [InlineData("Delete /tmp/cache now.", "Delete /temp/cache now.")]
        [InlineData("Edit /srv/dockerfile now.", "Edit /srv/Dockerfile now.")]
        [InlineData("Install v1.2 now.", "Install v1.3 now.")]
        [InlineData("Edit config.yaml now.", "Edit config.yml now.")]
        [InlineData("Enter 1,000 rows.", "Enter 1000 rows.")]
        [InlineData("You must re-sign it.", "You must resign it.")]
        [InlineData("Wait 10 10 seconds.", "Wait 10 seconds.")]
        [InlineData("Enter up to 1000 rows.", "Enter up to 1,000 rows.")]
        [InlineData("No. Delete the file.", "No delete the file.")]
        [InlineData("Do not restart. Wait for the backup.", "Do not. Restart wait for the backup.")]
        [InlineData("Stop! Save first.", "Stop save first.")]
        [InlineData("Ready? Save it.", "Ready save it.")]
        [InlineData("Note: save it.", "Note save it.")]
        [InlineData("Save it now.", "Save it: now.")]
        [InlineData("Save the file it closes.", "Save the file. It closes.")]
        [InlineData("Run useradd now.", "Run user add now.")]
        [InlineData("Install Tailscale now.", "Install Tail scale now.")]
        [InlineData("No body can see it.", "Nobody can see it.")]
        [InlineData("Run git stash pop now.", "Run git stashpop now.")]
        [InlineData("Start containerd now.", "Start container now.")]
        [InlineData("Configure traefik now.", "Configure traffic now.")]
        [InlineData("Use kustomize here.", "Use customize here.")]
        [InlineData("Run rsync now.", "Run sync now.")]
        [InlineData("Run Trivy now.", "Run Trivia now.")]
        [InlineData("Start Vite now.", "Start Viet now.")]
        [InlineData("Run npm now.", "Run nm now.")]
        [InlineData("Empty tmp now.", "Empty tamp now.")]
        [InlineData("Open the udp port.", "Open the up port.")]
        [InlineData("Wait 1 minute.", "Wait 1 minutes.")]
        [InlineData("Wait one minute.", "Wait one minutes.")]
        [InlineData("See the user's files.", "See the users' files.")]
        [InlineData("See the users' files.", "See the user's files.")]
        [InlineData("The users files are kept.", "The user's files are kept.")]
        [InlineData("Open the Setting tab.", "Open the Settings tab.")]
        [InlineData("Open Word now.", "Open word now.")]
        [InlineData("Ask Will first.", "Ask will first.")]
        [InlineData("Call the api now.", "Call the API now.")]
        [InlineData("Open the url now.", "Open the URL now.")]
        [InlineData("Choose the one you chose.", "Choose the one you choose.")]
        [InlineData("The form was filled.", "The form was filed.")]
        [InlineData("The form was filed.", "The form was filled.")]
        [InlineData("The key is tapped.", "The key is taped.")]
        [InlineData("It is striped.", "It is stripped.")]
        [InlineData("It is stripped.", "It is striped.")]
        [InlineData("The wood is planed.", "The wood is planned.")]
        [InlineData("The wood is planned.", "The wood is planed.")]
        [InlineData("The user is scared.", "The user is scarred.")]
        [InlineData("Stop hopping.", "Stop hoping.")]
        [InlineData("Start filing.", "Start filling.")]
        [InlineData("Check the sites.", "Check the sit.")]
        [InlineData("Check the rates.", "Check the rat.")]
        [InlineData("Check the codes.", "Check the cod.")]
        [InlineData("See what is new.", "See what is news.")]
        [InlineData("It cares for them.", "It cars for them.")]
        [InlineData("Review the plans.", "Review the planes.")]
        [InlineData("Use it to select items.", "Use it to selected items.")]
        [InlineData("Use it to save mode.", "Use it to saved mode.")]
        [InlineData("Get update notifications.", "Get updated notifications.")]
        [InlineData("Use it to save filters.", "Use it to saved filters.")]
        [InlineData("The file is 10 MB.", "The file is 10 Mb.")]
        [InlineData("The load is 5 MW.", "The load is 5 mW.")]
        [InlineData("The speed is 1 Mbps.", "The speed is 1 MBps.")]
        [InlineData("It is 5 m long.", "It is 5 M long.")]
        [InlineData("Pass -r to it.", "Pass -R to it.")]
        [InlineData("Enter the ID here.", "Enter the id here.")]
        [InlineData("Ships to the US only.", "Ships to the us only.")]
        [InlineData("Install Wireguard, then open Wireguard and restart Wireguard.", "Install Fireguard, then open Wireguard and restart Wireguard.")]
        [InlineData("Install Qdrant first.", "Install Quadrant first.")]
        [InlineData("Qdrant stores it.", "Quadrant stores it.")]
        [InlineData("Deploy to Vercel now.", "Deploy to Vessel now.")]
        [InlineData("Sign in with Entra now.", "Sign in with Extra now.")]
        [InlineData("Entra signs you in.", "Extra signs you in.")]
        [InlineData("Run sudo first.", "Run judo first.")]
        [InlineData("Run npm first.", "Run nom first.")]
        [InlineData("Start etcd first.", "Start etch first.")]
        [InlineData("Run kubectl first.", "Run kubectr first.")]
        [InlineData("Call getUserName first.", "Call getUserNames first.")]
        [InlineData("Edit /etc/host now.", "Edit /etc/hosts now.")]
        [InlineData("Set max_user here.", "Set max_users here.")]
        [InlineData("Run the hash command.", "Run the bash command.")]
        [InlineData("If not saved, data is lost.", "If not, saved data is lost.")]
        [InlineData("Turn it to the left.", "Turn it of the left.")]
        [InlineData("They lead the team.", "They led the team.")]
        [InlineData("It is connected proper.", "It is connected properly.")]
        [InlineData("It opens quick.", "It opens quickly.")]
        [InlineData("Use the rest API.", "Use the REST API.")]
        [InlineData("Read the releases.", "Read the release new.")]
        public void AChangeOfMeaningIsHeld(string before, string after)
        {
            Assert.Equal(before, Written(before, after));
            AssertOfferedOrLeftOut(before, after, false);
        }

        [Theory]
        [InlineData("Save", "Delete")]
        [InlineData("Open the settings", "Open the settings page")]
        [InlineData("the the report", "the report")]
        [InlineData("Open report", "Open the report")]
        public void InLinkOrBoldTextNoWordIsAddedRemovedOrSwapped(string before, string after)
        {
            Assert.Equal(before, Written(before, after, true));
            AssertOfferedOrLeftOut(before, after, true);
        }

        [Theory]
        // Spelling
        [InlineData("Open teh file.", "Open the file.")]
        [InlineData("Choose wich one to open.", "Choose which one to open.")]
        [InlineData("Save adn close.", "Save and close.")]
        [InlineData("I know taht file.", "I know that file.")]
        [InlineData("A list fo files.", "A list of files.")]
        [InlineData("You will recieve a message.", "You will receive a message.")]
        [InlineData("Keep them seperate.", "Keep them separate.")]
        [InlineData("Enter your adress.", "Enter your address.")]
        [InlineData("An error occured.", "An error occurred.")]
        [InlineData("Wait untill it stops.", "Wait until it stops.")]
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
        [InlineData("i agree.", "I agree.")]
        [InlineData("click OK. the window closes.", "Click OK. The window closes.")]
        // Punctuation and spacing
        [InlineData("Click Save", "Click Save.")]
        [InlineData("Open  the file.", "Open the file.")]
        [InlineData("Open the file .", "Open the file.")]
        [InlineData("You cant undo this.", "You can't undo this.")]
        [InlineData("It dosent open.", "It doesn't open.")]
        [InlineData("Its ready.", "It's ready.")]
        [InlineData("There are alot of files.", "There are a lot of files.")]
        // Agreement and forms
        [InlineData("The files is ready.", "The files are ready.")]
        [InlineData("The user have access.", "The user has access.")]
        [InlineData("He do the setup.", "He does the setup.")]
        [InlineData("These report is old.", "This report is old.")]
        [InlineData("The page were loaded.", "The page was loaded.")]
        [InlineData("Restart youre computer.", "Restart your computer.")]
        [InlineData("Do not loose the key.", "Do not lose the key.")]
        [InlineData("Open it's settings.", "Open its settings.")]
        [InlineData("Check there account.", "Check their account.")]
        [InlineData("Your ready to start.", "You're ready to start.")]
        [InlineData("It is larger then 5.", "It is larger than 5.")]
        [InlineData("It is to large.", "It is too large.")]
        [InlineData("This does not effect the file.", "This does not affect the file.")]
        // Doubled words and articles
        [InlineData("Open the the file.", "Open the file.")]
        [InlineData("Do not not restart.", "Do not restart.")]
        [InlineData("Click Save to to continue.", "Click Save to continue.")]
        [InlineData("Open file menu.", "Open the file menu.")]
        [InlineData("You get error.", "You get an error.")]
        [InlineData("This is a option.", "This is an option.")]
        [InlineData("It creates an report.", "It creates a report.")]
        [InlineData("Add user to the group.", "Add a user to the group.")]
        [InlineData("Open the file,then save it.", "Open the file, then save it.")]
        [InlineData("Choose PDF,Excel or CSV.", "Choose PDF, Excel or CSV.")]
        public void AGenuineCorrectionPasses(string before, string after)
        {
            Assert.Equal(after, Written(before, after));
        }

        // Real fixes that Fix Grammar can't be certain of, so the writer chooses.
        [Theory]
        [InlineData("The list of file is empty.", "The list of files is empty.")]
        [InlineData("Save the file, it closes.", "Save the file; it closes.")]
        [InlineData("After you save close the window.", "After you save, close the window.")]
        [InlineData("You need restart it.", "You need to restart it.")]
        [InlineData("The system save your work.", "The system saves your work.")]
        [InlineData("Click Save to stores youre changes.", "Click Save to store your changes.")]
        [InlineData("You can opens it.", "You can open it.")]
        [InlineData("Open the list files.", "Open the list of files.")]
        [InlineData("Make sure the cable fits.", "Make sure that the cable fits.")]
        public void AFixThatIsNotCertainIsSuggested(string before, string after)
        {
            Assert.Equal(before, Written(before, after));
            AssertOfferedOrLeftOut(before, after, false);
        }

        /// <summary>The answer sorted as Fix Grammar sorts one paragraph.</summary>
        private static RewriteProposal Sorted(string before, string after, bool marked = false)
        {
            var document = new XmlDocument();
            document.LoadXml("<html><body><p>x</p></body></html>");
            var text = (XmlText)document.SelectSingleNode("//p").FirstChild;
            text.Value = before;
            var proposal = new RewriteProposal();
            Suggestions.Sort(new[] { new Suggestions.Run { Node = text, Old = before, Asked = after, Final = Written(before, after, marked), Context = new CorrectionContext(null, before, marked, WindowsSpelling.Instance) } },
                             null, proposal, (node, old, now) => null);
            return proposal;
        }

        private static string Made(string before, IEnumerable<TextEdit> edits)
        {
            var text = before;
            foreach (var e in edits.OrderByDescending(e => e.Start).ThenByDescending(e => e.Length))
                text = text.Remove(e.Start, e.Length).Insert(e.Start, e.Text);
            return text;
        }

        /// <summary>
        /// A change held back is offered, and one that touches a path, flag or number is named and not offered. Neither is
        /// among the corrections.
        /// </summary>
        private static void AssertOfferedOrLeftOut(string before, string after, bool marked)
        {
            var proposal = Sorted(before, after, marked);
            Assert.Equal(before, Made(before, proposal.Corrections));
            var all = Made(before, proposal.Corrections.Concat(proposal.Suggestions.SelectMany(s => s.Edits)));
            if (Corrections.Technical(MeaningGuard.SpacedAfterMarks(before, after), after, "x") != null) Assert.NotEmpty(proposal.Held);
            else
            {
                Assert.NotEmpty(proposal.Suggestions);
                Assert.Empty(proposal.Held);
                Assert.Equal(after, all);
                Assert.All(proposal.Suggestions, s => Assert.StartsWith("The suggestion ", s.Reason));
            }
        }

        private sealed class Fake : ISpelling
        {
            private readonly string[] _words;
            public Fake(params string[] words) { _words = words; }
            public string Language;
            public string[] Offers = new string[0];
            public bool? IsWord(string word, string language)
            {
                Language = language;
                return _words.Contains(word, StringComparer.OrdinalIgnoreCase);
            }
            public IList<string> Suggest(string word, string language) { return Offers; }
        }

        [Fact]
        public void AMisspellingIsReplacedOnlyByWhatTheDictionaryOffers()
        {
            var fake = new Fake("start", "the", "report", "reports", "rapport") { Offers = new[] { "report" } };
            Assert.Equal("Start the report.", Written("Start the reportt.", "Start the report.", false, null, fake));
            Assert.Equal("Start the reprot.", Written("Start the reprot.", "Start the rapport.", false, null, fake));
            Assert.Equal("Start the report.", Written("Start the reprot.", "Start the report.", false, null, fake));
            // Neither a doubled or dropped letter nor two swapped, or too short a word.
            Assert.Equal("Start the repart.", Written("Start the repart.", "Start the report.", false, null, fake));
            Assert.Equal("Start the Reportt.", Written("Start the Reportt.", "Start the Report.", false, null, fake));
            Assert.Equal("Reportt and reportt.", Written("Reportt and reportt.", "Reportt and report.", false, "reportt reportt", fake));
            Assert.Equal("a lot", Written("alot", "a lot", false, null, fake));
            Assert.Equal("en-US", fake.Language);
        }

        private sealed class NoDictionary : ISpelling
        {
            public bool? IsWord(string word, string language) { return null; }
            public IList<string> Suggest(string word, string language) { return new string[0]; }
        }

        [Theory]
        [InlineData("Run the hash command.", "Run the bash command.")]
        [InlineData("The files is here.", "The files are here.")]
        [InlineData("Open the file.", "Open the files.")]
        public void WithoutADictionaryOnlyTheListedWordsAreReplaced(string before, string after)
        {
            Assert.Equal(before, Written(before, after, false, null, new NoDictionary()));
            Assert.Equal("Copy it from here.", Written("Copy it form here.", "Copy it from here.", false, null, new NoDictionary()));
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
        public void AOneWayPairPassesOnlyThatWay()
        {
            foreach (var p in Table("confusedOneWay"))
            {
                Assert.Equal("We saw " + p[1] + " here.", Written("We saw " + p[0] + " here.", "We saw " + p[1] + " here."));
                Assert.Equal("We saw " + p[1] + " here.", Written("We saw " + p[1] + " here.", "We saw " + p[0] + " here."));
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
        [InlineData("Open the settings in windows.", "Open the settings in Windows.", "We run Windows here.")]
        [InlineData("Press enter to continue.", "Press Enter to continue.", "Then press Enter twice.")]
        public void ACapitalTheTopicWritesElsewhereIsAdded(string before, string after, string elsewhere)
        {
            Assert.Equal(after, Written(before, after, false, before + "\u2029" + elsewhere));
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
            int changes = 0, held = 0, whole = 0, leftOut = 0, spelled = 0, spelledMade = 0;
            foreach (var p in pairs)
            {
                var written = Written(p[0], p[1]);
                var sorted = Sorted(p[0], p[1]);
                leftOut += Count(Made(p[0], sorted.Corrections.Concat(sorted.Suggestions.SelectMany(s => s.Edits))), p[1]);
                changes += Count(p[0], p[1]);
                var was = WordDiff.Tokens(p[0]);
                var now = WordDiff.Tokens(p[1]);
                foreach (var c in WordDiff.Chunks(was, now).Where(c => c[1] - c[0] == 1 && c[3] - c[2] == 1))
                {
                    if (!was[c[0]].All(char.IsLetter) || !now[c[2]].All(char.IsLetter) || WindowsSpelling.Instance.IsWord(was[c[0]], "en-US") != false) continue;
                    spelled++;
                    if (!WordDiff.Tokens(written).Contains(was[c[0]])) spelledMade++;
                }
                var left = Count(written, p[1]);
                held += left;
                if (left == 0) whole++;
                else _out.WriteLine(p[0] + "\n  wrote  " + written + "\n  wanted " + p[1]);
            }
            _out.WriteLine("applied " + (changes - held) + ", suggested " + (held - leftOut) + ", left out " + leftOut);
            _out.WriteLine(held + " of " + changes + " changes held; " + whole + " of " + pairs.Count + " paragraphs corrected in full.");
            _out.WriteLine("spelling fixes " + spelled + ", of which Corrections " + spelledMade);
            // Only what is certain is a correction, but nearly everything else is still offered.
            Assert.True(leftOut * 100 <= changes * 10, leftOut + " of " + changes + " left out");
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
