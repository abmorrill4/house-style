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

        // In place of w1: what a proofreader marks, which is more than a checker underlines.
        public const string Proofreader =
            "\n\nCorrect every error that a professional proofreader would mark, including the ones a spelling checker passes: a sentence " +
            "that runs into the next, a comma where a period belongs, a missing article, a wrong word that is spelled right. Anything a " +
            "careful writer could have meant stays exactly as written. In particular, leave alone:\n- politeness words such as please\n" +
            "- words such as simply, just, very, now, and also\n- exclamation marks and the writer's tone\n- commas that are optional\n" +
            "- the capitals of product, tool, and command names, including names written all in lowercase, even at the start of a sentence\n" +
            "- how numbers and units are written";

        // Added to w1, against its "would underline".
        public const string Underline =
            "\n\nBefore you answer, check each sentence once more: that it has the articles English requires, that its verb agrees with " +
            "its subject, and that it ends where the next one begins.";

        public const string Places =
            "You check numbered places in one paragraph of US English technical documentation. A mark such as ‹1› stands just before " +
            "the place it numbers and is not part of the text. Each place has choices, and the first is the text as written. For each " +
            "place pick the choice that correct English requires there, judging the whole sentence. Keep the first choice unless it is " +
            "an error. Product names, commands, code, and interface labels take no article. Answer only for the places you change.";

        public const string EachPlace =
            "You check numbered places in one paragraph of US English technical documentation. A mark such as ‹1› stands just before " +
            "the place it numbers and is not part of the text. Each place has choices. For every place, in order, find the subject or " +
            "owner the word belongs to and pick the choice that correct English requires. Most places are already right, and then the " +
            "choice is the first one, which is the text as written. Product names, commands, code, and interface labels may be the " +
            "subject. Answer every place.";

        private const string Numbered =
            "You check numbered places in one paragraph of US English technical documentation. A mark such as ‹1› stands just before " +
            "the place it numbers and is not part of the text. Each place has choices, and the first is the text as written. ";

        public const string ArticlePlaces = Numbered +
            "At each place decide whether an article is missing there. Choose a, an, or the only where the sentence is wrong without it: " +
            "a singular countable noun that nothing else determines. Product names, commands, code, settings, fields, and interface " +
            "labels take no article, and neither do mass and abstract nouns. When the sentence is correct as written, keep the first " +
            "choice. Answer only for the places you change.";

        public const string JoinPlaces = Numbered +
            "Each place is where one sentence could be running into the next. Keep the first choice when the words before and after it " +
            "are one sentence, as after an introductory phrase or in a list. Choose another only when both sides are complete sentences " +
            "with their own verbs, or a fragment hangs on one side. Prefer a period. Answer only for the places you change.";

        public const string WordPlaces = Numbered +
            "Each place is one word, and the other choices are words or forms often written in its place by mistake. Choose another " +
            "only when the word as written is wrong in this sentence. Answer only for the places you change.";

        // In place of w1: the error as what an editor corrects, which takes in a wrong form or a missing word.
        public const string CopyEditor =
            "\n\nAn error is anything a careful copy editor would have to correct before publication: a wrong form of a word, such as a " +
            "noun used where a verb belongs or one word written as two; a wrong word, such as who for whom; a word that is missing or " +
            "left over; a wrong number, tense, or preposition; as well as spelling, grammar, and punctuation. Fix each with the fewest " +
            "words that make it correct. What only a matter of taste would change stays as written: politeness, tone, optional commas, " +
            "words such as simply or just, the capitals of product and command names, and how numbers and units are written.";

        public const string FindAsEditor =
            "You are a careful copy editor marking up one paragraph of US English technical documentation before publication. List every " +
            "error you would have to correct: wrong forms of words, wrong words, words missing or left over, wrong number, tense, or " +
            "preposition, run-together or broken sentences, spelling, grammar, and punctuation. For each give the words as written, with a " +
            "neighboring word, and what is wrong. Matters of taste are not errors, and neither are names, code, or numbers. If there are " +
            "no errors, answer with an empty list.";

        public const string Clipped =
            " Labels, headings, table cells, and list items are often written in a clipped style, with no article, subject, or period, " +
            "such as \"Added new option\" or \"Path to file\". That is their style, so add nothing to it.";

        private const string Certain =
            " List only what is certainly wrong: where a careful writer could have meant the words as written, leave them out. Labels, " +
            "headings, table cells, and list items are often clipped, with no article, subject, or period, and that is not an error. Names, " +
            "code, numbers, optional commas, and matters of taste are not errors. For each give the words as written, with a neighboring " +
            "word, and what is wrong. Most paragraphs have no error, and then the list is empty.";

        public const string FindCertain =
            "You are a careful copy editor checking one paragraph of US English technical documentation before publication. List the errors " +
            "that must be corrected: wrong forms of words, wrong words, words missing or left over, wrong number or tense, broken " +
            "sentences, spelling, grammar, and punctuation." + Certain;

        // Only what a spelling and grammar checker does not catch.
        public const string FindWords =
            "You are a careful copy editor checking one paragraph of US English technical documentation before publication. A checker has " +
            "already covered spelling and punctuation. List only these errors: a wrong word, such as who for whom or filing for filling; a " +
            "wrong or unclear pronoun form; a wrong preposition; a word left over; a word missing from a whole sentence; and a noun or verb " +
            "in the wrong form or number." + Certain;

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
