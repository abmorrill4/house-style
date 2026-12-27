using System.Collections.Generic;

namespace FlareAI.Flare
{
    /// <summary>
    /// The commands that show in a menu (Lint Topic's, Rewrite's and the editor's right-click menu) and those menus.
    /// They are apart from <see cref="Commands"/>, which is where code uses them, so the docs screenshots of the menus
    /// depend on this file only and a new ribbon button doesn't make them stale.
    /// </summary>
    internal static class MenuCommands
    {
        public static readonly CommandInfo LintTopic = new CommandInfo
        {
            Id = "check", Label = "Lint Topic", KeyTip = "L", Icon = "check", Group = Commands.GroupLint,
            Tooltip = "Lint this topic against your style guide."
        };
        public static readonly CommandInfo LintRulesOnly = new CommandInfo
        {
            Id = "rulesonly", Label = "Rules Only", KeyTip = "N", Icon = "check", Group = Commands.GroupLint,
            Tooltip = "Lint this topic against your style guide rules only. No AI is used."
        };
        public static readonly CommandInfo LintRulesAndAi = new CommandInfo
        {
            Id = "rulesai", Label = "Rules and AI Review", KeyTip = "V", Icon = "check", Group = Commands.GroupLint,
            Tooltip = "Lint this topic against your style guide rules and the AI review."
        };
        public static readonly CommandInfo ReviewAgain = new CommandInfo
        {
            Id = "reviewagain", Label = "Review Again with AI", KeyTip = "K", Icon = "check", Group = Commands.GroupLint,
            Tooltip = "Lint this topic and have the AI review every section again, even ones you haven't changed."
        };
        public static readonly CommandInfo Rewrite = new CommandInfo
        {
            Id = "rewrite", Label = "Rewrite", KeyTip = "R", Icon = "rewrite", Group = Commands.GroupAi,
            Tooltip = "Rewrite the selected text with AI."
        };
        // Not in All, the ribbon or the Tool Strip menu: they are items of Rewrite's menu (<see cref="RewriteMenu"/>).
        public static readonly CommandInfo Simplify = new CommandInfo
        {
            Id = "simplify", Label = "Simplify", Icon = "rewrite", Group = Commands.GroupAi,
            Tooltip = "Rewrite the selected text in plainer words."
        };
        public static readonly CommandInfo Shorten = new CommandInfo
        {
            Id = "shorten", Label = "Shorten", Icon = "rewrite", Group = Commands.GroupAi,
            Tooltip = "Rewrite the selected text with fewer words."
        };
        public static readonly CommandInfo Ask = new CommandInfo
        {
            Id = "ask", Label = "Ask AI", KeyTip = "A", Icon = "ask", Group = Commands.GroupAi,
            Tooltip = "Ask the AI a question about the selected text, or tell it what to change."
        };
        // Not in All, the ribbon or the Tool Strip menu: it is a right-click item only.
        public static readonly CommandInfo AddRuleFromSelection = new CommandInfo
        {
            Id = "addselection", Label = "Add Rule from Selection", Icon = "rules", Group = Commands.GroupGuide,
            Tooltip = "Add a style guide rule that starts from the selected text."
        };

        /// <summary>The items of Lint Topic's menu: the checks Lint Topic runs, and a new AI review.</summary>
        public static readonly IList<CommandInfo> LintMenu = new List<CommandInfo> { LintRulesOnly, LintRulesAndAi, ReviewAgain };

        /// <summary>The items of Rewrite's menu and of the right-click Rewrite item: the one-click rewrites.</summary>
        public static readonly IList<CommandInfo> RewriteMenu = new List<CommandInfo> { Simplify, Shorten };

        /// <summary>The commands that need an open topic and a selection or paragraph, offered on right-click.</summary>
        public static readonly IList<CommandInfo> Context = new List<CommandInfo> { LintTopic, Rewrite, Ask };
    }
}
