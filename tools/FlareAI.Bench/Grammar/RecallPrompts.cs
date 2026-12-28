namespace FlareAI.Bench.Grammar
{
    /// <summary>The words of the parts in Recall.cs.</summary>
    internal static class Prompts
    {
        public const string Kinds =
            "\n\nThese errors are easy to read past, so look for each:\n" +
            "- Two sentences run together: \"Select Save the file is written.\" becomes \"Select Save. The file is written.\"\n" +
            "- Two sentences joined by a comma: \"The service stops, it restarts later.\" becomes \"The service stops. It restarts later.\"\n" +
            "- A fragment: \"Restart the agent. Which reads the file.\" becomes \"Restart the agent, which reads the file.\"\n" +
            "- A missing a, an, or the: \"Open settings page.\" becomes \"Open the settings page.\"\n" +
            "- A missing possessive apostrophe: \"the users password\" becomes \"the user's password\".\n" +
            "- A verb that disagrees with its subject: \"The list of files are sorted.\" becomes \"The list of files is sorted.\"\n" +
            "- A wrong word that is spelled right: \"Check weather the file exists.\" becomes \"Check whether the file exists.\"\n" +
            "- A space missing or doubled: \"the file.Then\" becomes \"the file. Then\".";

        public const string Walk =
            "\n\nRead the text once for each of these, in turn, before you answer: sentences run together or joined by a comma; " +
            "sentence fragments; missing a, an, or the; possessive apostrophes; subject and verb agreement; verb forms; a and an; " +
            "words spelled right but wrong for the sentence; misspellings; doubled words; capitals at the start of a sentence; " +
            "end punctuation; missing or doubled spaces.";

        public const string List =
            "\n\nFirst list under errors every error you see, with the words as written and what is wrong. Then give under changes " +
            "the pieces that fix the errors in your list.";

        public const string Find =
            "You proofread one paragraph of US English technical documentation and list its errors without correcting them. Look for " +
            "sentences run together or joined by a comma, fragments, missing articles, possessive apostrophes, agreement, verb forms, " +
            "wrong words that are spelled right, misspellings, doubled words, capitals, end punctuation, and spaces. For each error give " +
            "the words as written, with a neighboring word, and what is wrong. Style, tone, word choice, and optional commas are not " +
            "errors. Names, code, and numbers are not errors. Text between ⟦ and ⟧ markers is what may be edited. If there are no errors, " +
            "answer with an empty list.";

        public const string Found = "A proofreader saw these. Correct each one that really is an error, and any other error you see:\n";

        public const string Recheck =
            "You check a proofreader's work on one paragraph of US English technical documentation. You see the original and the " +
            "corrected text. List only the errors that are still in the corrected text: sentences run together or joined by a comma, " +
            "fragments, missing articles, possessive apostrophes, agreement, verb forms, wrong words that are spelled right, misspellings, " +
            "doubled words, capitals, end punctuation, and spaces. For each give the words as written in the corrected text and what is " +
            "wrong. Style, tone, word choice, and optional commas are not errors. Most corrected texts have none, and then answer with " +
            "an empty list.";

        public const string Boundaries =
            "You check one thing in one paragraph of US English technical documentation, given as XHTML: where its sentences end. The " +
            "pieces you may edit are marked ⟦r1⟧like this⟦/r1⟧.\n\n" +
            "Fix only these: two sentences run together with nothing between them; two sentences joined by only a comma; and a fragment " +
            "that belongs to the sentence beside it. Fix them with punctuation, a capital, or a joining word such as and, but, so, or " +
            "because. Change nothing else, even another error. A list item, a label, or a heading without a verb is not a fragment. Most " +
            "paragraphs are already right.";

        public const string Articles =
            "You check two things in one paragraph of US English technical documentation, given as XHTML: articles and possessives. The " +
            "pieces you may edit are marked ⟦r1⟧like this⟦/r1⟧.\n\n" +
            "Add a, an, or the where English requires one and it is missing, and correct a wrong one. Add or move a possessive " +
            "apostrophe where one noun owns the next: \"the users password\" becomes \"the user's password\". Change nothing else, even " +
            "another error. Product names, interface labels, commands, and code take no new article. Most paragraphs are already right.";
    }
}
