using System.Collections.Generic;
using FlareAI.Core.Settings;

namespace FlareAI.Flare
{
    /// <summary>One command: the same label, tooltip, key tip and icon wherever it appears.</summary>
    internal sealed class CommandInfo
    {
        public string Id, Label, Tooltip, KeyTip, Icon, Group;
        /// <summary>The label in Flare's right-click menu, which also holds Flare's own items.</summary>
        public string ContextLabel { get { return "House Style: " + Label; } }
    }

    /// <summary>
    /// The one place command text lives. The ribbon, the Tool Strip menu and toolbar, the editor's right-click menu,
    /// Settings and the Help menu are all built from this table, so a command cannot be named differently in two places.
    /// Adding a command here (and a handler in Plugin.cs) is all it takes. The ribbon shows the commands that fit
    /// the writer's guide (<see cref="Ribbon"/>); the rest are reached from Settings or the Help menu. The AI toggle is on the ribbon
    /// only, because a Tool Strip menu item cannot change its label.
    /// </summary>
    internal static class Commands
    {
        public const string GroupLint = "Lint", GroupAi = "AI", GroupGuide = "Style Guide", GroupOptions = "Options";

        public static readonly CommandInfo LintTopic = new CommandInfo
        {
            Id = "check", Label = "Lint Topic", KeyTip = "L", Icon = "check", Group = GroupLint,
            Tooltip = "Lint this topic against your style guide."
        };
        public static readonly CommandInfo LintProject = new CommandInfo
        {
            Id = "project", Label = "Lint Project", KeyTip = "P", Icon = "project", Group = GroupLint,
            Tooltip = "Lint every topic and snippet in this project."
        };
        public static readonly CommandInfo LintFolders = new CommandInfo
        {
            Id = "folders", Label = "Lint Folders…", KeyTip = "F", Icon = "project", Group = GroupLint,
            Tooltip = "Lint the topics and snippets in the folders you pick."
        };
        public static readonly CommandInfo LintRulesOnly = new CommandInfo
        {
            Id = "rulesonly", Label = "Rules Only", KeyTip = "N", Icon = "check", Group = GroupLint,
            Tooltip = "Lint this topic against your style guide rules only. No AI is used."
        };
        public static readonly CommandInfo LintRulesAndAi = new CommandInfo
        {
            Id = "rulesai", Label = "Rules and AI Review", KeyTip = "V", Icon = "check", Group = GroupLint,
            Tooltip = "Lint this topic against your style guide rules and the AI review."
        };
        public static readonly CommandInfo ReviewAgain = new CommandInfo
        {
            Id = "reviewagain", Label = "Review Again with AI", KeyTip = "K", Icon = "check", Group = GroupLint,
            Tooltip = "Lint this topic and have the AI review every section again, even ones you haven't changed."
        };
        /// <summary>Added to Lint Topic's tooltip, after a space, while Rules Only is the remembered choice.</summary>
        public const string RulesOnlyNote = "Rules Only is on. Select the arrow to add the AI review.";
        public static readonly CommandInfo ShowIssues = new CommandInfo
        {
            Id = "issues", Label = "Reopen Issues", KeyTip = "E", Icon = "check", Group = GroupLint,
            Tooltip = "Reopen the issues from your last lint."
        };
        public static readonly CommandInfo Rewrite = new CommandInfo
        {
            Id = "rewrite", Label = "Rewrite", KeyTip = "R", Icon = "rewrite", Group = GroupAi,
            Tooltip = "Rewrite the selected text with AI."
        };
        // Not in All, the ribbon or the Tool Strip menu: they are items of Rewrite's menu (<see cref="RewriteMenu"/>).
        public static readonly CommandInfo Simplify = new CommandInfo
        {
            Id = "simplify", Label = "Simplify", Icon = "rewrite", Group = GroupAi,
            Tooltip = "Rewrite the selected text in plainer words."
        };
        public static readonly CommandInfo Shorten = new CommandInfo
        {
            Id = "shorten", Label = "Shorten", Icon = "rewrite", Group = GroupAi,
            Tooltip = "Rewrite the selected text with fewer words."
        };
        public static readonly CommandInfo FixGrammar = new CommandInfo
        {
            Id = "fixgrammar", Label = "Fix Grammar", Icon = "rewrite", Group = GroupAi,
            Tooltip = "Correct the grammar, spelling, and punctuation of the selected text."
        };
        public static readonly CommandInfo Ask = new CommandInfo
        {
            Id = "ask", Label = "Ask AI", KeyTip = "A", Icon = "ask", Group = GroupAi,
            Tooltip = "Ask the AI a question about the selected text, or tell it what to change."
        };
        /// <summary>The AI on/off toggle. Its label reads the saved state (AI On or AI Off). Ribbon only.</summary>
        public static readonly CommandInfo AiToggle = new CommandInfo
        {
            Id = "ai", Label = AiSwitch.OnLabel, KeyTip = "Z", Icon = "ask", Group = GroupAi,
            Tooltip = AiSwitch.Tooltip
        };
        public static readonly CommandInfo Rules = new CommandInfo
        {
            Id = "rules", Label = "Rules", KeyTip = "U", Icon = "rules", Group = GroupLint,
            Tooltip = "View the style guide rules and enable or disable them."
        };
        public static readonly CommandInfo AddRule = new CommandInfo
        {
            Id = "addrule", Label = "Add Rule", KeyTip = "C", Icon = "rules", Group = GroupLint,
            Tooltip = "Add a rule to your style guide."
        };
        // Not in All, the ribbon or the Tool Strip menu: it is a right-click item only.
        public static readonly CommandInfo AddRuleFromSelection = new CommandInfo
        {
            Id = "addselection", Label = "Add Rule from Selection", Icon = "rules", Group = GroupGuide,
            Tooltip = "Add a style guide rule that starts from the selected text."
        };
        public static readonly CommandInfo NewTopic = new CommandInfo
        {
            Id = "newtopic", Label = "New Topic", KeyTip = "3", Icon = "newtopic", Group = GroupAi,
            Tooltip = "Draft a new topic from notes or files."
        };
        public static readonly CommandInfo TopicMetadata = new CommandInfo
        {
            Id = "assist", Label = "Topic Metadata", KeyTip = "M", Icon = "assist", Group = GroupAi,
            Tooltip = "Suggest a description, keywords, and other metadata for this topic."
        };
        public static readonly CommandInfo Introduction = new CommandInfo
        {
            Id = "intro", Label = "Write an Introduction", KeyTip = "J", Icon = "assist", Group = GroupAi,
            Tooltip = "Draft an introduction from the text in this topic."
        };
        public static readonly CommandInfo Settings = new CommandInfo
        {
            Id = "settings", Label = "Settings", KeyTip = "S", Icon = "settings", Group = GroupOptions,
            Tooltip = "Change your AI and style guide settings."
        };
        public static readonly CommandInfo Help = new CommandInfo
        {
            Id = "help", Label = "Help", KeyTip = "H", Icon = "help", Group = GroupOptions,
            Tooltip = "Open the House Style user guide."
        };
        public static readonly CommandInfo RuleDecisions = new CommandInfo
        {
            Id = "tune", Label = "Rule Decisions", KeyTip = "D", Icon = "tune", Group = GroupGuide,
            Tooltip = "See how writers handle each rule, and review change requests."
        };
        public static readonly CommandInfo ImportRules = new CommandInfo
        {
            Id = "build", Label = "Import Rules", KeyTip = "I", Icon = "build", Group = GroupGuide,
            Tooltip = "Add rules to your style guide from an existing document."
        };
        public static readonly CommandInfo TestRules = new CommandInfo
        {
            Id = "validate", Label = "Test Rules", KeyTip = "T", Icon = "validate", Group = GroupGuide,
            Tooltip = "Check that each rule catches its own examples."
        };
        // The team's own guide: one split button on everyone's ribbon.
        public static readonly CommandInfo GuideSettings = new CommandInfo
        {
            Id = "guidesettings", Label = "Style Guide Settings", KeyTip = "Q", Icon = "rules", Group = GroupGuide,
            Tooltip = "Change the name of your style guide, its owners, and whether Google's rules are used."
        };
        public static readonly CommandInfo NewGuide = new CommandInfo
        {
            Id = "newguide", Label = "New Style Guide", KeyTip = "1", Icon = "build", Group = GroupGuide,
            Tooltip = "Start an empty style guide for your team."
        };
        public static readonly CommandInfo ShareGuide = new CommandInfo
        {
            Id = "shareguide", Label = "Share with My Team", KeyTip = "2", Icon = "assist", Group = GroupGuide,
            Tooltip = "Copy your style guide to a folder your team can open."
        };
        /// <summary>The items of Style Guide Settings' menu.</summary>
        public static readonly IList<CommandInfo> GuideMenu = new List<CommandInfo> { NewGuide, ShareGuide };

        // Not on the ribbon: Settings (Advanced tab) and the Help menu open these.
        public static readonly CommandInfo ExportLlm = new CommandInfo
        {
            Id = "llm", Label = "Export for LLMs", KeyTip = "X", Icon = "llm", Group = GroupOptions,
            Tooltip = "Add Markdown for each topic, plus llms.txt, to a built HTML output."
        };
        public static readonly CommandInfo Diagnostics = new CommandInfo
        {
            Id = "diag", Label = "Diagnostics", KeyTip = "G", Icon = "diag", Group = GroupOptions,
            Tooltip = "Show what House Style sees in the open topic, to send to support."
        };
        public static readonly CommandInfo WhatsNew = new CommandInfo
        {
            Id = "whatsnew", Label = "What's New", KeyTip = "W", Icon = "whatsnew", Group = GroupOptions,
            Tooltip = "See what changed in this version of House Style."
        };
        public static readonly CommandInfo Tour = new CommandInfo
        {
            Id = "tour", Label = "Start the Tour Again", KeyTip = "O", Icon = "help", Group = GroupOptions,
            Tooltip = "Practice a first lint step by step."
        };
        public static readonly CommandInfo MyRequests = new CommandInfo
        {
            Id = "requests", Label = "My Requests", KeyTip = "Y", Icon = "tune", Group = GroupLint,
            Tooltip = "See your rule change requests and the owners' answers."
        };
        public static readonly CommandInfo ReportProblem = new CommandInfo
        {
            Id = "report", Label = "Report a Problem…", KeyTip = "B", Icon = "help", Group = GroupOptions,
            Tooltip = "Tell the House Style team what went wrong."
        };

        /// <summary>The user guide on the project site, opened by Help.</summary>
        public const string UserGuideUrl = "https://gethousestyle.com/docs/";

        /// <summary>Every command, in ribbon order.</summary>
        public static readonly IList<CommandInfo> All = new List<CommandInfo>
        {
            LintTopic, LintRulesOnly, LintRulesAndAi, ReviewAgain, LintProject, LintFolders, ShowIssues, Rules, AddRule,
            NewTopic, Rewrite, Ask, AiToggle, TopicMetadata, Introduction,
            RuleDecisions, ImportRules, TestRules,
            GuideSettings, NewGuide, ShareGuide,
            Settings, Help,
            ExportLlm, Diagnostics, WhatsNew, Tour, ReportProblem, MyRequests
        };

        /// <summary>The style guide owner's tools, shown to anyone who can change the guide.</summary>
        public static readonly IList<CommandInfo> OwnerOnly = new List<CommandInfo> { RuleDecisions, ImportRules, TestRules };

        /// <summary>The items of the Help menu (Help itself opens the user guide). Report a Problem is also in Settings.</summary>
        public static readonly IList<CommandInfo> HelpMenu = new List<CommandInfo> { WhatsNew, Tour, ReportProblem };

        /// <summary>The items of Lint Topic's menu: the checks Lint Topic runs, and a new AI review.</summary>
        public static readonly IList<CommandInfo> LintMenu = new List<CommandInfo> { LintRulesOnly, LintRulesAndAi, ReviewAgain };

        /// <summary>The item of Lint Project's menu: lint part of the project.</summary>
        public static readonly IList<CommandInfo> ProjectMenu = new List<CommandInfo> { LintFolders };

        /// <summary>The items of Rewrite's menu and of the right-click Rewrite item: the one-click rewrites.</summary>
        public static readonly IList<CommandInfo> RewriteMenu = new List<CommandInfo> { Simplify, Shorten, FixGrammar };

        /// <summary>The ribbon's split buttons and their menu items. The button runs its own command.</summary>
        public static readonly IDictionary<CommandInfo, IList<CommandInfo>> SplitMenus = new Dictionary<CommandInfo, IList<CommandInfo>>
        {
            { LintTopic, LintMenu }, { LintProject, ProjectMenu }, { Rewrite, RewriteMenu }, { Help, HelpMenu }, { GuideSettings, GuideMenu }
        };

        /// <summary>
        /// The ribbon, in order; groups appear in the order of their first command. Everyone gets Lint Topic, Lint Project,
        /// Rules, New Topic, Rewrite, Ask AI, the AI On or AI Off toggle, Topic Metadata, Settings, Help and the Style Guide group with
        /// Style Guide Settings, whose menu has New Style Guide and Share with My Team. Someone who can change the guide also
        /// gets Rule Decisions (which has the requests), Import Rules and Test Rules. Anyone else on a team guide gets
        /// My Requests.
        /// </summary>
        /// <param name="canChangeGuide">The guide is the writer's own, or the team guide lists no owners or lists them.</param>
        /// <param name="teamGuide">A team style guide is configured.</param>
        public static IList<CommandInfo> Ribbon(bool canChangeGuide, bool teamGuide = false)
        {
            var list = new List<CommandInfo> { LintTopic, LintProject, ShowIssues, Rules, AddRule };
            if (!canChangeGuide && teamGuide) list.Add(MyRequests);
            list.AddRange(new[] { NewTopic, Rewrite, Ask, AiToggle, TopicMetadata, Introduction });
            if (canChangeGuide) list.AddRange(OwnerOnly);
            list.Add(GuideSettings);
            list.Add(Settings);
            list.Add(Help);
            return list;
        }

        /// <summary>The commands that need an open topic and a selection or paragraph, offered on right-click.</summary>
        public static readonly IList<CommandInfo> Context = new List<CommandInfo> { LintTopic, Rewrite, Ask };

        /// <summary>The Tool Strip menu, in order; null is a separator. The parameters are those of <see cref="Ribbon"/>.</summary>
        public static IList<CommandInfo> Menu(bool canChangeGuide, bool teamGuide = false)
        {
            var list = new List<CommandInfo> { LintTopic, LintRulesOnly, LintRulesAndAi, ReviewAgain, LintProject, LintFolders, ShowIssues, Rules, AddRule };
            if (!canChangeGuide && teamGuide) list.Add(MyRequests);
            list.AddRange(new CommandInfo[] { NewTopic, Rewrite, Ask, TopicMetadata, Introduction, null });
            if (canChangeGuide) list.AddRange(OwnerOnly);
            list.Add(GuideSettings); list.AddRange(GuideMenu); list.Add(null);
            list.Add(Settings); list.Add(Help); list.Add(WhatsNew); list.Add(Tour); list.Add(ReportProblem);
            return list;
        }

        /// <summary>The Tool Strip toolbar (the most used commands).</summary>
        public static readonly IList<CommandInfo> Toolbar = new List<CommandInfo> { LintTopic, Rewrite, Ask };
    }
}
