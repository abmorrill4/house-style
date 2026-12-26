```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Guideline |  |  | Use "select" instead of "click" in procedures. | Warning |  | Click Save to keep your changes. | Select Save to keep your changes. | In procedures, use "select". |
| Guideline |  |  | Use "press" only for physical keys, never for on-screen buttons. | Error |  | Press Save to keep your changes. | Select Save to keep your changes. | Never "press" an on-screen button. |
| Guideline |  |  | Use "data" as a singular noun in UI text. | Warning |  | The data are saved every hour. | The data is saved every hour. | Don't use "data" as a plural in UI text ("the data is", not "the data are"). |
| Guideline |  |  | Avoid "kill" unless you are quoting a command. | Warning |  | Kill the process from the menu. | Stop the process from the menu. | Avoid "kill" everywhere except when quoting a command such as `kill -9`. |
| Guideline |  |  | Write "dashboard" in lowercase unless it is part of a customer-facing dashboard name. | Warning |  | Open the Dashboard to see trends. | Open the dashboard to see trends. | "Dashboard" is lowercase unless it's part of the name of a dashboard the customer sees, such as Revenue Dashboard. |
| Guideline |  |  | Say "customer" in marketing and release notes. | Warning |  | Each client saves hours every week. | Each customer saves hours every week. | Say "customer" in marketing and release notes. |
| Guideline |  |  | Say "client" in API docs when you mean the calling program. | Warning |  | The customer sends a request to the endpoint. | The client sends a request to the endpoint. | In API docs, say "client" when you mean the calling program. |
| Guideline |  |  | Omit "currently", "now" and "new" from help topics. | Warning | They go out of date. | Currently, you can export to CSV. | You can export to CSV. | Don't write "currently", "now" or "new" in help topics, because they go out of date. |
| Guideline |  |  | Omit "just" when it means "only" or "simply". | Error |  | Just select Save. | Select Save. | Never write "just" to mean "only" or "simply". |
| Guideline |  |  | Use "through" or "by using" instead of "via" outside API docs. | Warning |  | Sign in via single sign-on. | Sign in through single sign-on. | "Via" is fine in API docs. |
| Word | allow you to, allows you to | you can |  | Warning |  | This setting allows you to export reports. | With this setting, you can export reports. | "Allow you to" — rewrite to "you can". |
| Guideline |  |  | Use "turn on" and "turn off" for settings, not "enable" and "disable". | Warning |  | Enable notifications in Settings. | Turn on notifications in Settings. | Use "turn on" and "turn off" for settings. |
| Guideline |  |  | Omit "etc." from UI text. | Warning |  | Export to CSV, JSON, etc. | Export to CSV or JSON. | Don't use "etc." in UI text. |
| Term | back-end, back end | backend |  | Warning |  | The back-end stores the results. | The backend stores the results. | "Backend" and "frontend" are one word, no hyphen, everywhere. |
| Term | front-end, front end | frontend |  | Warning |  | The front end shows the results. | The frontend shows the results. | "Backend" and "frontend" are one word, no hyphen, everywhere. |
| Guideline |  |  | Hyphenate "real-time" before a noun and write "real time" after it. | Warning |  | Alerts are updated in real-time. | Alerts are updated in real time. | "Real-time" is hyphenated before a noun ("real-time alerts") and open after it ("updated in real time"). |
| Term | Lumen IQ, lumenIQ | LumenIQ |  | Error |  | Ask Lumen IQ to summarize the report. | Ask LumenIQ to summarize the report. | Never "Lumen IQ" or "lumenIQ". |
| Guideline |  |  | Keep the package name lumeniq in lowercase in code samples. | Warning |  | import LumenIQ | import lumeniq | In code samples the package name `lumeniq` stays lowercase. |
| Term | DataStudio, Data studio, data studio | Data Studio |  | Warning |  | Open data studio to edit the query. | Open Data Studio to edit the query. | Data Studio (two words, both capitals) is the editor. |
| Term | web hook, web-hook | webhook |  | Warning |  | Create a web hook for the event. | Create a webhook for the event. | "webhook" is one lowercase word. |
| Guideline |  |  | Write "webhook" with a lowercase first letter. | Warning |  | Create a Webhook for the event. | Create a webhook for the event. | "webhook" is one lowercase word. |
| Guideline |  |  | Write SQL, JSON and CSV in all capitals in prose, but keep file extensions such as .csv lowercase. | Warning |  | Export the report as a csv file. | Export the report as a CSV file. | "SQL", "JSON", "CSV" are all capitals in prose. |
| Guideline |  |  | Start each release note item with a past-tense verb. | Warning |  | Fix the export error. | Fixed the export error. | Start each item with a past-tense verb ("Fixed", "Added"). |
| Guideline |  |  | Omit the first person plural "we" from release notes. | Warning |  | We fixed the export error. | Fixed the export error. | Don't write "we". |
```