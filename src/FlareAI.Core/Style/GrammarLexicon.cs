using System;
using System.Collections.Generic;
using System.Linq;

namespace FlareAI.Core.Style
{
    /// <summary>The words the grammar checks know the forms of. A verb that isn't here is left alone.</summary>
    internal static class GrammarLexicon
    {
        internal sealed class Verb
        {
            public string Base, Third, Past, Participle, Gerund;
        }

        // Regular verbs. A trailing + doubles the last letter before -ed and -ing.
        private const string Regular =
            "accept access accommodate admit+ act activate adapt add adjust affect allow amend apply appear approve archive arrive ask assign attach " +
            "attempt audit authenticate authorize avoid back become balance behave block boot browse bundle cache calculate call cancel capture cause " +
            "change charge check choose clean clear click clone close collect combine commit+ compare compile complete compute configure confirm " +
            "conflict connect consume contain continue control+ convert convey copy correspond count cover crash create customize debug+ declare " +
            "decode decrease define delay delete deliver depend deploy describe detach detect determine develop disable disconnect discover display " +
            "download drag+ drop+ duplicate edit emit+ enable encode encrypt end enforce enter estimate evaluate examine exceed exclude execute " +
            "exist exit expand expect expire explain export expose extend extract fail fetch fill filter finish fix flag+ follow force format+ " +
            "forward fulfill gather generate grant group guarantee guide handle happen help hide highlight host identify ignore implement imply " +
            "import improve include increase indicate inherit initialize inject insert inspect install integrate interact intercept introduce " +
            "invalidate investigate invite invoke involve issue join label launch learn leave like limit link list listen load locate lock log+ " +
            "look maintain manage map+ mark match measure merge migrate minimize mirror modify monitor mount move multiply name navigate need note " +
            "notice notify obtain occur+ offer omit+ open operate opt+ order organize output override overwrite own parse pass paste pause perform " +
            "persist pick place plan+ play plug+ point poll populate post prefer+ prepare present preserve press prevent preview print proceed " +
            "process produce program+ prompt protect provide provision publish pull purchase purge push query queue raise range reach receive " +
            "recognize recommend record recover redirect reduce refer+ reference refresh refuse register reject relate release reload remain " +
            "remember remind remove rename render renew reopen reorder repeat replace replicate reply report represent reproduce request require " +
            "reserve resize resolve respect respond restart restore restrict result resume retain retrieve retry return reuse reveal review revoke " +
            "rotate route save scale scan+ schedule scroll search secure seem select separate serve share shift ship+ show sign simplify skip+ " +
            "slide solve sort specify start stay step+ stop+ store stream structure submit+ subscribe succeed suggest summarize supply support " +
            "suppress suspend switch synchronise synchronize target terminate test toggle trace track transfer+ transform translate treat trigger " +
            "trim+ try turn type uninstall unlink unlock unpack unsubscribe update upgrade upload use validate vary verify view visit wait want " +
            "warn watch wish work wrap+ create paginate enroll expand reboot tap+";

        // base,3rd,past,participle,-ing
        private static readonly string[] Irregular =
        {
            "be,is,was,been,being", "have,has,had,had,having", "do,does,did,done,doing", "go,goes,went,gone,going", "get,gets,got,gotten,getting",
            "make,makes,made,made,making", "take,takes,took,taken,taking", "see,sees,saw,seen,seeing", "give,gives,gave,given,giving",
            "find,finds,found,found,finding", "keep,keeps,kept,kept,keeping", "run,runs,ran,run,running", "set,sets,set,set,setting",
            "put,puts,put,put,putting", "send,sends,sent,sent,sending", "build,builds,built,built,building", "write,writes,wrote,written,writing",
            "read,reads,read,read,reading", "choose,chooses,chose,chosen,choosing", "begin,begins,began,begun,beginning",
            "hang,hangs,hung,hung,hanging", "hold,holds,held,held,holding", "lose,loses,lost,lost,losing", "leave,leaves,left,left,leaving",
            "mean,means,meant,meant,meaning", "meet,meets,met,met,meeting", "pay,pays,paid,paid,paying", "rebuild,rebuilds,rebuilt,rebuilt,rebuilding",
            "reset,resets,reset,reset,resetting", "sell,sells,sold,sold,selling", "show,shows,showed,shown,showing", "split,splits,split,split,splitting",
            "tell,tells,told,told,telling", "throw,throws,threw,thrown,throwing", "hide,hides,hid,hidden,hiding", "draw,draws,drew,drawn,drawing",
            "become,becomes,became,become,becoming", "overwrite,overwrites,overwrote,overwritten,overwriting", "let,lets,let,let,letting",
            "bring,brings,brought,brought,bringing", "buy,buys,bought,bought,buying", "come,comes,came,come,coming", "cut,cuts,cut,cut,cutting",
            "know,knows,knew,known,knowing", "bind,binds,bound,bound,binding", "stand,stands,stood,stood,standing", "speak,speaks,spoke,spoken,speaking"
        };

        public static readonly Dictionary<string, Verb> Bases = new Dictionary<string, Verb>(StringComparer.Ordinal);
        /// <summary>Each form that isn't a base, with the verb it belongs to.</summary>
        public static readonly Dictionary<string, Verb> Thirds = new Dictionary<string, Verb>(StringComparer.Ordinal),
            Pasts = new Dictionary<string, Verb>(StringComparer.Ordinal), Participles = new Dictionary<string, Verb>(StringComparer.Ordinal),
            Gerunds = new Dictionary<string, Verb>(StringComparer.Ordinal);

        static GrammarLexicon()
        {
            foreach (var row in Irregular.Select(r => r.Split(',')))
                Add(new Verb { Base = row[0], Third = row[1], Past = row[2], Participle = row[3], Gerund = row[4] });
            foreach (var word in Regular.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var b = word.TrimEnd('+');
                if (Bases.ContainsKey(b)) continue;
                var last = word.EndsWith("+", StringComparison.Ordinal) ? b + b[b.Length - 1] : b;
                var consonantY = b.Length > 2 && b.EndsWith("y", StringComparison.Ordinal) && "aeiou".IndexOf(b[b.Length - 2]) < 0;
                var silentE = b.EndsWith("e", StringComparison.Ordinal);
                var past = silentE ? b + "d" : consonantY ? b.Substring(0, b.Length - 1) + "ied" : last + "ed";
                var third = consonantY ? b.Substring(0, b.Length - 1) + "ies"
                    : b.EndsWith("s", StringComparison.Ordinal) || b.EndsWith("x", StringComparison.Ordinal) || b.EndsWith("z", StringComparison.Ordinal)
                      || b.EndsWith("ch", StringComparison.Ordinal) || b.EndsWith("sh", StringComparison.Ordinal) || b.EndsWith("o", StringComparison.Ordinal) ? b + "es" : b + "s";
                var gerund = silentE && !b.EndsWith("ee", StringComparison.Ordinal) ? b.Substring(0, b.Length - 1) + "ing" : last + "ing";
                Add(new Verb { Base = b, Third = third, Past = past, Participle = past, Gerund = gerund });
            }
        }

        private static void Add(Verb v)
        {
            Bases[v.Base] = v;
            if (v.Third != v.Base) Thirds[v.Third] = v;
            if (v.Past != v.Base) Pasts[v.Past] = v;
            if (v.Participle != v.Base) Participles[v.Participle] = v;
            Gerunds[v.Gerund] = v;
        }

        /// <summary>Words the documentation the checks were built on writes often, so a near miss of one is a typo of it.</summary>
        public static readonly HashSet<string> Common = Words("common-words.txt");

        private static HashSet<string> Words(string name)
        {
            using (var stream = typeof(GrammarLexicon).Assembly.GetManifestResourceStream("FlareAI.Core.Style." + name))
            using (var reader = new System.IO.StreamReader(stream))
                return Set(reader.ReadToEnd().Replace('\r', ' ').Replace('\n', ' '));
        }

        public static HashSet<string> Set(string words)
        {
            return new HashSet<string>(words.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
        }
    }
}
