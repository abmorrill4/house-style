```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Guideline | | | Use select instead of click in procedures. | Warning | | Click Save to continue. | Select Save to continue. | In procedures, use "select". |
| Guideline | | | Reserve press for physical keys and never use it for on-screen buttons. | Error | | Press Save to continue. | Select Save to continue. | Never "press" an on-screen button. |
| Guideline | | | Use data as a singular noun in UI text. | Warning | | The data are updated hourly. | The data is updated hourly. | Don't use "data" as a plural in UI text ("the data is", not "the data are"). |
| Guideline | | | Avoid kill except when quoting a command such as kill -9. | Warning | | Kill the process when it hangs. | Stop the process when it hangs. | Avoid "kill" everywhere except when quoting a command such as `kill -9`. |
| Guideline | | | Write dashboard in lowercase unless it is part of the name of a dashboard the customer sees. | Warning | | Open the Dashboard to see trends. | Open the dashboard to see trends. | "Dashboard" is lowercase unless it's part of the name of a dashboard the customer sees, such as Revenue Dashboard. |
| Guideline | | | Use customer instead of client in marketing and release notes. | Warning | | Fixed an issue where a client could not export reports. | Fixed an issue where a customer could not export reports. | Say "customer" in marketing and release notes. |
| Guideline | | | Use client in API docs when you mean the calling program. | Warning | | The customer sends a request to the endpoint. | The client sends a request to the endpoint. | In API docs, say "client" when you mean the calling program. |
| Guideline | | | Avoid currently, now and new in help topics. | Warning | They go out of date. | Data Studio now supports CSV export. | Data Studio supports CSV export. | Don't write "currently", "now" or "new" in help topics, because they go out of date. |
| Guideline | | | Avoid using just to mean only or simply. | Error | | Just select Save. | Select Save. | Never write "just" to mean "only" or "simply". |
| Guideline | | | Use through or by using instead of via outside API docs. | Warning | | Sign in via your company account. | Sign in through your company account. | Elsewhere write "through" or "by using". |
| Word | allow you to | you can | | Warning | | Filters allow you to narrow results. | With filters, you can narrow results. | "Allow you to" — rewrite to "you can". |
| Guideline | | | Use turn on and turn off for settings, and use enable and disable only for API parameters. | Warning | | Enable the alerts setting. | Turn on the alerts setting. | Use "turn on" and "turn off" for settings. |
| Guideline | | | Avoid etc. in UI text. | Warning | | Export to CSV, JSON, etc. | Export to CSV or JSON. | Don't use "etc." in UI text. |
| Pattern | \b[Bb]ack[-\s]end\b | backend | | Warning | | The back-end service restarts nightly. | The backend service restarts nightly. | "Backend" and "frontend" are one word, no hyphen, everywhere. |
| Pattern | \b[Ff]ront[-\s]end\b | frontend | | Warning | | The front end loads faster now. | The frontend loads faster. | "Backend" and "frontend" are one word, no hyphen, everywhere. |
| Guideline | | | Hyphenate real-time before a noun and write real time as two words after it. | Warning | | Get real time alerts. | Get real-time alerts. | "Real-time" is hyphenated before a noun ("real-time alerts") and open after it ("updated in real time"). |
| Term | Lumen IQ, lumenIQ | LumenIQ | | Error | | Ask Lumen IQ to summarize the report. | Ask LumenIQ to summarize the report. | Never "Lumen IQ" or "lumenIQ". |
| Guideline | | | Keep the package name lumeniq in lowercase in code samples. | Warning | | In the code sample, import LumenIQ. | In the code sample, import lumeniq. | In code samples the package name `lumeniq` stays lowercase. |
| Term | DataStudio, Data studio, data studio | Data Studio | | Warning | | Open data studio to edit the query. | Open Data Studio to edit the query. | Data Studio (two words, both capitals) is the editor. |
| Term | web hook, Web hook, WebHook | webhook | | Warning | | Create a web hook to receive events. | Create a webhook to receive events. | "webhook" is one lowercase word. |
| Guideline | | | Write webhook in lowercase. | Warning | | Create a Webhook to receive events. | Create a webhook to receive events. | "webhook" is one lowercase word. |
| Guideline | | | Write SQL, JSON and CSV in all capitals in prose. | Warning | | Export the report as a csv file. | Export the report as a CSV file. | "SQL", "JSON", "CSV" are all capitals in prose. |
| Guideline | | | Keep file extensions such as .csv in lowercase. | Warning | | Save the file as report.CSV. | Save the file as report.csv. | File extensions like .csv stay lowercase. |
| Guideline | | | Start each release note item with a past-tense verb. | Warning | | Adds a CSV export option. | Added a CSV export option. | Start each item with a past-tense verb ("Fixed", "Added"). |
| Guideline | | | Avoid first person plural such as we in release notes. | Warning | | We fixed the export error. | Fixed the export error. | Don't write "we". |
```