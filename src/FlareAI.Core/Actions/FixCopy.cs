namespace FlareAI.Core.Actions
{
    /// <summary>The words Fix Grammar uses for how sure it is, and for the settings that go by it.</summary>
    public static class FixCopy
    {
        public const string ShowSetting = "Show fixes", ChangeAllSetting = "Change All changes";

        /// <summary>The choices of each setting, in the order of <see cref="ShowValues"/> and <see cref="ChangeAllValues"/>.</summary>
        public static readonly string[] ShowChoices = { "All", "Medium and High", "High only" };
        public static readonly string[] ChangeAllChoices = { "Every fix", "Medium and High confidence", "High confidence only" };

        /// <summary>What the settings file holds for each choice. The default is empty.</summary>
        public static readonly string[] ShowValues = { "", "medium", "high" };
        public static readonly string[] ChangeAllValues = { "all", "", "high" };

        /// <summary>Said when the writer's "Show fixes" setting leaves nothing on the list.</summary>
        public const string NothingAtSetting = "Nothing to change at your Show fixes setting.";

        /// <summary>The lowest level the "Show fixes" setting lists.</summary>
        public static FixLevel Shown(string value)
        {
            return value == "high" ? FixLevel.High : value == "medium" ? FixLevel.Medium : FixLevel.Low;
        }

        /// <summary>The lowest level Change All changes.</summary>
        public static FixLevel ChangedByAll(string value)
        {
            return value == "high" ? FixLevel.High : value == "all" ? FixLevel.Low : FixLevel.Medium;
        }

        public static string ChangeAllTip(string value)
        {
            return value == "all" ? "Make every change in the list as tracked changes."
                : value == "high" ? "Make every High confidence change in the topic as tracked changes."
                : "Make every Medium and High confidence change in the topic as tracked changes.";
        }
    }
}
