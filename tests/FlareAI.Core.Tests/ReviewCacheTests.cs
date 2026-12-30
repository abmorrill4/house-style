using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FlareAI.Core.Actions;
using FlareAI.Core.Llm;
using Newtonsoft.Json.Linq;
using Xunit;

namespace FlareAI.Core.Tests
{
    [Collection("Core statics")]   // reads Paths.Root, which other tests of the collection change
    public class ReviewCacheTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "flareai-reviews-" + Guid.NewGuid().ToString("N"));

        private string Folder { get { return Path.Combine(_dir, "reviews"); } }

        public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private static ReviewUnit Unit(string identity) { return new ReviewUnit { Identity = identity, Context = "c" }; }

        private static List<StyleFinding> One(string replacement = "y")
        {
            return new List<StyleFinding> { new StyleFinding { Source = "ai", Rule = "r", RuleId = "company:x/1", Excerpt = "x", Replacement = replacement } };
        }

        [Fact]
        public void SavedAnswersDoNotPushOutSavedReviews()
        {
            foreach (var cache in new[] { new ReviewCache(2), new ReviewCache(2, Folder) })
            {
                cache.Put(Unit("a"), One());
                for (var i = 0; i < 12; i++) cache.PutAnswer("answer" + i, "{}");
                Assert.NotNull(cache.Get(Unit("a")));
                Assert.Null(cache.GetAnswer("answer0"));
                Assert.NotNull(cache.GetAnswer("answer11"));
            }
        }

        [Fact]
        public void Hits_ReturnIndependentCopies_AndTheLeastRecentlyUsedIsDropped()
        {
            foreach (var cache in new[] { new ReviewCache(2), new ReviewCache(2, Folder) })
            {
                cache.Put(Unit("a"), One());
                var first = cache.Get(Unit("a"));
                first[0].Replacement = null;               // anchoring mutates findings; the cache must not see it
                Assert.Equal("y", cache.Get(Unit("a"))[0].Replacement);
                Assert.Null(cache.Get(Unit("b")));
                cache.Put(Unit("b"), One());
                Assert.NotNull(cache.Get(Unit("a")));      // used: now newer than "b"
                cache.Put(Unit("c"), One());
                Assert.Null(cache.Get(Unit("b")));
                Assert.NotNull(cache.Get(Unit("a")));
                Assert.NotNull(cache.Get(Unit("c")));
            }
        }

        [Fact]
        public void SavedReviewsLoadInANewSession()
        {
            new ReviewCache(10, Folder).Put(Unit("topic"), One(null));
            var hit = new ReviewCache(10, Folder).Get(Unit("topic"));
            Assert.Single(hit);
            Assert.Equal("company:x/1", hit[0].RuleId);
            Assert.Null(hit[0].Replacement);
            Assert.Empty(Directory.GetFiles(Folder, "*.tmp"));
        }

        [Fact]
        public void TwoCachesOverOneFolder_LoseNothing()
        {
            var a = new ReviewCache(1000, Folder);
            var b = new ReviewCache(1000, Folder);   // a second Flare window
            var threads = new[] { a, b }.Select((cache, n) => new Thread(() =>
            {
                for (var i = 0; i < 50; i++) { cache.Put(Unit(n + "-" + i), One()); cache.Put(Unit("both-" + i), One()); }
            })).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => t.Join());
            var reader = new ReviewCache(1000, Folder);
            for (var i = 0; i < 50; i++)
            {
                Assert.NotNull(reader.Get(Unit("0-" + i)));
                Assert.NotNull(reader.Get(Unit("1-" + i)));
                Assert.NotNull(reader.Get(Unit("both-" + i)));
            }
            Assert.NotNull(a.Get(Unit("1-7")));      // each sees what the other saved
            Assert.Empty(Directory.GetFiles(Folder, "*.tmp"));
        }

        [Fact]
        public void TheOldSingleFile_IsDeleted_AndAnotherVersionsReviewIsDiscarded()
        {
            Directory.CreateDirectory(Folder);
            var old = Paths.In("reviews.json");   // in the settings folder (redirected for tests)
            Directory.CreateDirectory(Paths.Root);
            File.WriteAllText(old, "[{\"Key\":\"k\",\"Value\":[{\"Excerpt\":\"x\"}]}]");
            var other = Path.Combine(Folder, "a.0.json");
            File.WriteAllText(other, "{\"V\":1,\"Findings\":[],\"Segments\":[],\"Fixes\":[]}");
            var cache = new ReviewCache(10, Folder);
            Assert.False(File.Exists(old));
            Assert.Null(cache.Get(Unit("a")));
            Assert.False(File.Exists(other));
        }

        [Fact]
        public void AReviewThatCannotBeOpenedRightNow_IsKept()
        {
            var cache = new ReviewCache(10, Folder);
            cache.Put(Unit("a"), One());
            var file = Directory.GetFiles(Folder, "a.*.json").Single();
            // Unreadable but deletable, as when another window is replacing the file.
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Delete))
                Assert.Null(cache.Get(Unit("a")));
            Assert.True(File.Exists(file));
            Assert.Single(cache.Get(Unit("a")));
        }

        [Fact]
        public void SavesCutShortMoreThanADayAgo_AreRemovedWhenTheStoreOpens()
        {
            Directory.CreateDirectory(Folder);
            string stale = Path.Combine(Folder, "stale.tmp"), current = Path.Combine(Folder, "current.tmp");
            File.WriteAllText(stale, "{");
            File.WriteAllText(current, "{");
            File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddDays(-2));
            new ReviewCache(10, Folder);
            Assert.False(File.Exists(stale));
            Assert.True(File.Exists(current));
        }

        [Fact]
        public void Clear_SaysWhenAReviewCouldNotBeDeleted()
        {
            var cache = new ReviewCache(10, Folder);
            cache.Put(Unit("a"), One());
            var file = Directory.GetFiles(Folder, "a.*.json").Single();
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.False(cache.Clear());
            Assert.True(cache.Clear());
            Assert.Equal("Saved AI reviews are cleared.", ReviewCache.ClearedNote(true));
            Assert.Equal("Some saved AI reviews couldn't be deleted. Try again in a moment.", ReviewCache.ClearedNote(false));
        }

        [Fact]
        public void SavedReviewsStayOnThisComputer_AndFollowARedirectedDataFolder()
        {
            var local = Paths.Folder(Environment.SpecialFolder.LocalApplicationData);
            Assert.Equal(Path.Combine(local, "FlareAI", "reviews"), Paths.DefaultReviews);
            Assert.True(Paths.IsRedirected);   // the test run's own folder
            Assert.Equal(Paths.In("reviews"), Paths.Reviews);
        }

        [Fact]
        public void ThePanesNotes_CountSections()
        {
            Assert.Equal("", ReviewCache.SavedNote(0, 5));
            Assert.Equal("  Used a saved AI review.", ReviewCache.SavedNote(1, 1));
            Assert.Equal("  Used saved AI reviews for 2 of 5 sections.", ReviewCache.SavedNote(2, 5));
            Assert.Equal("  Used saved AI reviews for all 5 sections.", ReviewCache.SavedNote(5, 5));
            Assert.Equal("Stopped after 2 of 5 sections. Lint Again reviews the rest.", ReviewCache.StoppedNote(2, 5, 0));
            Assert.Equal("Stopped after 2 of 5 sections. The others show their earlier AI issues.", ReviewCache.StoppedNote(2, 5, 3));
            Assert.Equal("Stopped after 2 of 5 sections. Some of the others show their earlier AI issues. Lint Again reviews the rest.", ReviewCache.StoppedNote(2, 5, 1));
            Assert.Equal("Stopped after 0 of 1 section. The others show their earlier AI issues.", ReviewCache.StoppedNote(0, 1, 1));
        }

        [Fact]
        public void TheCostLine_CountsSavedReviews()
        {
            Assert.Equal("AI this session: no calls yet, 1 saved review used", AiCost.Session(0, 0, 1));
            Assert.Equal("AI this session: 2 calls (under $0.01), 3 saved reviews used", AiCost.Session(2, 0.004, 3));
            Assert.Equal("AI this session: 1 call (about $0.02)", AiCost.Session(1, 0.02, 0));
        }

        [Fact]
        public void ACorruptReview_IsDiscarded_NeverTrusted()
        {
            var cache = new ReviewCache(10, Folder);
            foreach (var bad in new[] { "not json", "", "null", "{\"V\":2}", "{\"V\":2,\"Findings\":[null],\"Segments\":[],\"Fixes\":[],\"Above\":[],\"Headings\":[]}",
                                        "{\"V\":2,\"Findings\":[{}],\"Segments\":[],\"Fixes\":[],\"Above\":[],\"Headings\":[]}",
                                        "{\"V\":2,\"Findings\":[{\"Excerpt\":\"\"}],\"Segments\":[],\"Fixes\":[],\"Above\":[],\"Headings\":[]}",
                                        "{\"V\":2,\"Findings\":[],\"Segments\":[],\"Fixes\":[],\"Above\":[null],\"Headings\":[]}",
                                        "{\"V\":2,\"Findings\":[],\"Segments\":[],\"Fixes\":[{\"Segment\":0,\"At\":0,\"Finding\":3}],\"Above\":[],\"Headings\":[]}" })
            {
                cache.Put(Unit("a"), One());
                var file = Directory.GetFiles(Folder, "a.*.json").Single();
                File.WriteAllText(file, bad);
                Assert.Null(cache.Get(Unit("a")));
                Assert.False(File.Exists(file), bad);
            }
        }

        [Fact]
        public void Clear_DeletesEverySavedReview()
        {
            new ReviewCache(10, Folder).Put(Unit("a"), One());
            new ReviewCache(folder: Folder).Clear();
            Assert.Empty(Directory.GetFiles(Folder));
        }

        [Fact]
        public void TheSameUnitAskedForTwiceAtOnce_IsReviewedOnce()
        {
            var cache = new ReviewCache(10);
            var release = new ManualResetEventSlim();
            var started = new ManualResetEventSlim();
            int calls = 0, reusedCount = 0;
            Func<List<StyleFinding>> review = () => { Interlocked.Increment(ref calls); started.Set(); release.Wait(10000); return One(); };
            var results = new List<List<StyleFinding>>();
            ThreadStart ask = () =>
            {
                bool reused;
                var found = cache.GetOrReview(Unit("a"), false, review, out reused);
                if (reused) Interlocked.Increment(ref reusedCount);
                lock (results) results.Add(found);
            };
            var first = new Thread(ask); first.Start();
            Assert.True(started.Wait(10000));
            var second = new Thread(ask); second.Start();
            Assert.False(second.Join(200));   // waiting for the first
            release.Set();
            Assert.True(first.Join(10000) && second.Join(10000));
            Assert.Equal(1, calls);
            Assert.Equal(1, reusedCount);
            Assert.Equal(new[] { "y", "y" }, results.Select(r => r[0].Replacement));
            Assert.NotSame(results[0][0], results[1][0]);
        }

        [Fact]
        public void WhenTheFirstReviewFails_TheWaitingOneAsksItself()
        {
            var cache = new ReviewCache(10);
            var release = new ManualResetEventSlim();
            var started = new ManualResetEventSlim();
            Exception failure = null;
            var first = new Thread(() =>
            {
                bool reused;
                try { cache.GetOrReview(Unit("a"), false, () => { started.Set(); release.Wait(10000); throw new InvalidOperationException("no"); }, out reused); }
                catch (Exception ex) { failure = ex; }
            });
            first.Start();
            Assert.True(started.Wait(10000));
            var calls = 0;
            List<StyleFinding> got = null;
            var second = new Thread(() => { bool reused; got = cache.GetOrReview(Unit("a"), false, () => { calls++; return One(); }, out reused); });
            second.Start();
            release.Set();
            Assert.True(first.Join(10000) && second.Join(10000));
            Assert.NotNull(failure);
            Assert.Equal(1, calls);
            Assert.Single(got);
        }

        [Fact]
        public void AFreshReviewThatFails_KeepsTheSavedOne()
        {
            var cache = new ReviewCache(10);
            cache.Put(Unit("a"), One());
            bool reused;
            Assert.Throws<InvalidOperationException>(() => cache.GetOrReview(Unit("a"), true, () => { throw new InvalidOperationException(); }, out reused));
            Assert.NotNull(cache.Get(Unit("a")));
        }

        [Fact]
        public void TheKey_FollowsEverythingThatShapesTheAnswer_AndNothingElse()
        {
            Func<LlmRequest> request = () => new LlmRequest
            {
                Task = "review", System = "s", SystemPacks = "p", SystemTerms = "t", User = "u", Model = "claude-sonnet-5-5", Effort = "medium",
                Schema = new JObject { ["type"] = "object" }, CacheTtl = "1h", MaxTokens = 16000
            };
            Func<LlmRequest, string> direct = r => RequestKey.Of("anthropic\n" + AnthropicClient.BuildBody("", r));
            var key = direct(request());

            foreach (var change in new Action<LlmRequest>[] { r => r.System = "s2", r => r.SystemPacks = "p2", r => r.SystemTerms = "t2", r => r.User = "u2",
                                                              r => r.Model = "claude-opus-5-5", r => r.Effort = "high", r => r.Schema = new JObject { ["type"] = "array" } })
            {
                var r = request(); change(r);
                Assert.NotEqual(key, direct(r));
            }
            foreach (var change in new Action<LlmRequest>[] { r => r.CacheTtl = "5m", r => r.CacheTtl = "none", r => r.MaxTokens = 32000 })
            {
                var r = request(); change(r);
                Assert.Equal(key, direct(r));
            }
            Assert.NotEqual(key, RequestKey.Of(new BifrostClient("https://gateway.example", "k", "m", 60).Wire(request())));
            Assert.Equal(key, RequestKey.Of(new UnavailableClient("no key").Wire(request())));   // saved reviews are found without a key
            Assert.Equal(key, RequestKey.Of(new AnthropicClient(null, "k", "m", 60).Wire(request())));
        }
    }

    public class ReviewOrderTests
    {
        [Fact]
        public void ReviewOrderGroupsBySectionAndSplitsLongTopics()
        {
            var doc = new System.Xml.XmlDocument();
            doc.LoadXml("<html><body><h1>Title</h1><p>Intro utilize.</p><h2>Steps</h2><p>Click here to utilize it.</p></body></html>");
            var body = doc.DocumentElement["body"];
            var f1 = new StyleFinding { Excerpt = "utilize it", Before = "Click here to " };
            var f2 = new StyleFinding { Excerpt = "utilize", Before = "Intro " };
            ReviewOrder.Annotate(doc, new[] { f1, f2 });
            Assert.Equal("Steps", f1.Section);
            Assert.Equal("Title", f2.Section);
            Assert.True(f2.Order < f1.Order);
            Assert.False(f1.IsStale);

            var gone = new StyleFinding { Excerpt = "no longer here" };
            ReviewOrder.Annotate(doc, new[] { gone });
            Assert.True(gone.IsStale);

            var blocks = new List<System.Xml.XmlNode>();
            foreach (System.Xml.XmlNode n in body.ChildNodes) blocks.Add(n);
            Assert.Single(ReviewOrder.Sections(blocks));                       // short topic: one review
            Assert.Equal(2, ReviewOrder.Sections(blocks, 5, 10).Count);       // long topic: split at headings
            Assert.True(ReviewOrder.Sections(blocks, 1000000, 0, 1).Count > 1);
            Assert.All(ReviewOrder.Sections(blocks, 1000000, 0, 1), s => Assert.Single(s)); // over the cap: split between blocks
        }
    }
}
