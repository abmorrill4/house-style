# Lumen Analytics — how we word things (with the fine print)

Most of these depend on where you're writing. Read the whole line.

**Buttons and clicking**
- In procedures, use "select". In video scripts, "click" is fine.
- "Press" is only for physical keys. Never "press" an on-screen button.

**Words**
- Don't use "data" as a plural in UI text ("the data is", not "the data are"). Research reports may use the plural.
- Avoid "kill" everywhere except when quoting a command such as `kill -9`.
- "Dashboard" is lowercase unless it's part of the name of a dashboard the customer sees, such as Revenue Dashboard.
- Say "customer" in marketing and release notes. In API docs, say "client" when you mean the calling program.
- Don't write "currently", "now" or "new" in help topics, because they go out of date. Release notes can use "new".
- Never write "just" to mean "only" or "simply". "Just-in-time" is a feature term and is fine.
- "Via" is fine in API docs. Elsewhere write "through" or "by using".
- "Allow you to" — rewrite to "you can".
- Use "turn on" and "turn off" for settings. "Enable" and "disable" are OK only when describing API parameters.
- Don't use "etc." in UI text.
- "Backend" and "frontend" are one word, no hyphen, everywhere.
- "Real-time" is hyphenated before a noun ("real-time alerts") and open after it ("updated in real time").

**Names**
- LumenIQ is the assistant. Never "Lumen IQ" or "lumenIQ". In code samples the package name `lumeniq` stays lowercase.
- Data Studio (two words, both capitals) is the editor.
- "webhook" is one lowercase word.
- "SQL", "JSON", "CSV" are all capitals in prose. File extensions like .csv stay lowercase.

**Release notes only**
- Start each item with a past-tense verb ("Fixed", "Added").
- No first person plural. Don't write "we".
