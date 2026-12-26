```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Guideline |  |  | Use select instead of click in procedures. | Warning |  | Click Save to apply the changes. | Select Save to apply the changes. | In procedures, use "select". |
| Guideline |  |  | Use press only for physical keys, never for on-screen buttons. | Error |  | Press Save to apply the changes. | Select Save to apply the changes. | Never "press" an on-screen button. |
| Guideline |  |  | Use data as a singular noun in UI text. | Warning |  | The data are updated every hour. | The data is updated every hour. | Don't use "data" as a plural in UI text ("the data is", not "the data are"). |
| Guideline |  |  | Avoid kill except when quoting a command such as kill -9. | Warning |  | Kill the process to stop the job. | Stop the process to end the job. | Avoid "kill" everywhere except when quoting a command such as `kill -9`. |
| Guideline |  |  | Write dashboard in lowercase unless it is part of a customer-visible dashboard name. | Warning |  | Open the Dashboard to see your metrics. | Open the dashboard to see your metrics. | "Dashboard" is lowercase unless it's part of the name of a dashboard the customer sees, such as Revenue Dashboard. |
| Guideline |  |  | Say customer in marketing and release notes. | Warning |  | Our client saves hours every week. | Our customer saves hours every week. | Say "customer" in marketing and release notes. |
| Guideline |  |  | Say client in API docs when you mean the calling program. | Warning |  | The customer sends a request to the endpoint. | The client sends a request to the endpoint. | In API docs, say "client" when you mean the calling program. |
| Guideline |  |  | Avoid currently, now and new in help topics. | Warning | They go out of date. | The new editor currently supports exports. | The editor supports exports. | Don't write "currently", "now" or "new" in help topics, because they go out of date. |
| Guideline |  |  | Avoid just when it means only or simply. | Error |  | Just select Save to finish. | Select Save to finish. | Never write "just" to mean "only" or "simply". |
| Guideline |  |  | Write through or by using instead of via, except in API docs. | Warning |  | Export the report via the menu. | Export the report by using the menu. | Elsewhere write "through" or "by using". |
| Word | allow you to | you can |  | Warning |  | This option will allow you to sort the list. | With this option, you can sort the list. | "Allow you to" — rewrite to "you can". |
| Guideline |  |  | Use turn on and turn off for settings. | Warning |  | Enable the notification setting. | Turn on the notification setting. | Use "turn on" and "turn off" for settings. |
| Guideline |  |  | Use enable and disable only when describing API parameters. | Warning |  | Disable email alerts in Settings. | Turn off email alerts in Settings. | "Enable" and "disable" are OK only when describing API parameters. |
| Guideline |  |  | Avoid etc. in UI text. | Warning |  | Add filters, columns, etc. to the view. | Add filters and columns to the view. | Don't use "etc." in UI text. |
| Pattern | \b[Bb]ack[-\s]end\b | backend |  | Warning |  | The back-end service restarted. | The backend service restarted. | "Backend" and "frontend" are one word, no hyphen, everywhere. |
| Pattern | \b[Ff]ront[-\s]end\b | frontend |  | Warning |  | The front-end loads slowly. | The frontend loads slowly. | "Backend" and "frontend" are one word, no hyphen, everywhere. |
| Guideline |  |  | Hyphenate real-time before a noun. | Warning |  | The dashboard shows real time alerts. | The dashboard shows real-time alerts. | "Real-time" is hyphenated before a noun ("real-time alerts") and open after it ("updated in real time"). |
| Guideline |  |  | Write real time as two words after a noun. | Warning |  | The data is updated in real-time. | The data is updated in real time. | "Real-time" is hyphenated before a noun ("real-time alerts") and open after it ("updated in real time"). |
| Term | lumenIQ | LumenIQ |  | Error |  | Ask lumenIQ to summarize the report. | Ask LumenIQ to summarize the report. | Never "Lumen IQ" or "lumenIQ". |
| Pattern | \bLumen\sIQ\b | LumenIQ |  | Error |  | Ask Lumen IQ to summarize the report. | Ask LumenIQ to summarize the report. | Never "Lumen IQ" or "lumenIQ". |
| Guideline |  |  | Keep the package name lumeniq in lowercase in code samples. | Warning |  | Install the package with pip install LumenIQ. | Install the package with pip install lumeniq. | In code samples the package name `lumeniq` stays lowercase. |
| Term | DataStudio, Data studio, data studio | Data Studio |  | Warning |  | Open data studio to edit the query. | Open Data Studio to edit the query. | Data Studio (two words, both capitals) is the editor. |
| Pattern | \b[Ww]eb[-\s]hook\b | webhook |  | Warning |  | Create a web hook to send events. | Create a webhook to send events. | "webhook" is one lowercase word. |
| Guideline |  |  | Write webhook in lowercase. | Warning |  | Create a Webhook to send events. | Create a webhook to send events. | "webhook" is one lowercase word. |
| Guideline |  |  | Write SQL, JSON and CSV in all capitals in prose. | Warning |  | Export the results as json. | Export the results as JSON. | "SQL", "JSON", "CSV" are all capitals in prose. |
| Guideline |  |  | Keep file extensions such as .csv in lowercase. | Warning |  | Save the file as report.CSV. | Save the file as report.csv. | File extensions like .csv stay lowercase. |
| Guideline |  |  | Start each release note item with a past-tense verb. | Warning |  | Fixing the export error. | Fixed the export error. | Start each item with a past-tense verb ("Fixed", "Added"). |
| Guideline |  |  | Avoid first person plural in release notes. | Warning |  | We fixed the export error. | Fixed the export error. | Don't write "we". |
```