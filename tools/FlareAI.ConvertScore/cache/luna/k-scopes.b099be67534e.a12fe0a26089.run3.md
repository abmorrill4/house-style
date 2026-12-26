```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Use “select” in procedures and “click” in video scripts. | Warning |  | In this procedure, click Save. | In this procedure, select Save. | In procedures, use "select". |
| Guideline |  |  | Use “click” in video scripts. | Warning |  | Click the Save button. | Select the Save button. | In video scripts, "click" is fine. |
| Guideline |  |  | Use “press” only for physical keys. | Warning |  | Press the on-screen Save button. | Select the on-screen Save button. | "Press" is only for physical keys. |
| Guideline |  |  | Never use “press” for an on-screen button. | Error |  | Press the on-screen Save button. | Select the on-screen Save button. | Never "press" an on-screen button. |
| Guideline |  |  | Use “data” as a singular in UI text; plural use is allowed in research reports. | Warning |  | The data are ready. | The data is ready. | Don't use "data" as a plural in UI text ("the data is", not "the data are"). |
| Guideline |  |  | Avoid “kill” except when quoting a command. | Warning |  | Select Kill to stop the task. | Select Stop to end the task. | Avoid "kill" everywhere except when quoting a command such as `kill -9`. |
| Guideline |  |  | Write “dashboard” in lowercase unless it is part of a customer-visible dashboard name. | Warning |  | Open the Dashboard. | Open the dashboard. | "Dashboard" is lowercase unless it's part of the name of a dashboard the customer sees, such as Revenue Dashboard. |
| Guideline |  |  | Use “customer” in marketing and release notes. | Warning |  | We help every client succeed. | We help every customer succeed. | Say "customer" in marketing and release notes. |
| Guideline |  |  | Use “client” in API docs when referring to the calling program. | Warning |  | The customer sends the request. | The client sends the request. | In API docs, say "client" when you mean the calling program. |
| Guideline |  |  | Avoid “currently” in help topics. | Warning | They go out of date. | Currently, you can export reports. | You can export reports. | Don't write "currently", "now" or "new" in help topics, because they go out of date. |
| Guideline |  |  | Avoid “now” in help topics. | Warning | They go out of date. | You can now export reports. | You can export reports. | Don't write "currently", "now" or "new" in help topics, because they go out of date. |
| Guideline |  |  | Avoid “new” in help topics, but allow it in release notes. | Warning | They go out of date. | Try the new export tool. | Try the export tool. | Don't write "currently", "now" or "new" in help topics, because they go out of date. |
| Guideline |  |  | Use “new” in release notes when appropriate. | Warning |  | The new export tool is available. | The export tool is available. | Release notes can use "new". |
| Guideline |  |  | Avoid “just” when it means “only” or “simply”; allow “just-in-time” as a feature term. | Error |  | You can just select Save. | You can select Save. | Never write "just" to mean "only" or "simply". |
| Guideline |  |  | Use “via” only in API docs; elsewhere, write “through” or “by using.” | Warning |  | Send the report via email. | Send the report by using email. | "Via" is fine in API docs. |
| Word | Allow you to | you can |  | Warning |  | These settings allow you to customize reports. | These settings you can customize reports. | "Allow you to" — rewrite to "you can". |
| Guideline |  |  | Use “turn on” and “turn off” for settings. | Warning |  | Enable notifications in settings. | Turn on notifications in settings. | Use "turn on" and "turn off" for settings. |
| Guideline |  |  | Use “enable” and “disable” only when describing API parameters. | Warning |  | Enable notifications in settings. | Turn on notifications in settings. | "Enable" and "disable" are OK only when describing API parameters. |
| Guideline |  |  | Avoid “etc.” in UI text. | Warning |  | Choose a report, chart, etc. | Choose a report or chart. | Don't use "etc." in UI text. |
| Term | back-end, back end | backend |  | Warning |  | The back-end service is running. | The backend service is running. | "Backend" and "frontend" are one word, no hyphen, everywhere. |
| Term | front-end, front end | frontend |  | Warning |  | The front-end service is running. | The frontend service is running. | "Backend" and "frontend" are one word, no hyphen, everywhere. |
| Guideline |  |  | Hyphenate “real-time” before a noun and write “real time” after it. | Warning |  | Alerts are updated in real-time. | Alerts are updated in real time. | "Real-time" is hyphenated before a noun ("real-time alerts") and open after it ("updated in real time"). |
| Term | Lumen IQ, lumenIQ | LumenIQ |  | Error |  | Ask Lumen IQ for help. | Ask LumenIQ for help. | LumenIQ is the assistant. |
| Guideline |  |  | Write the package name “lumeniq” in lowercase in code samples. | Error |  | Install LumenIQ. | Install lumeniq. | In code samples the package name `lumeniq` stays lowercase. |
| Term | Data studio, data studio | Data Studio |  | Warning |  | Open Data studio. | Open Data Studio. | Data Studio (two words, both capitals) is the editor. |
| Term | Webhook, WebHook, web hook, web-hook | webhook |  | Warning |  | Configure the Webhook. | Configure the webhook. | "webhook" is one lowercase word. |
| Guideline |  |  | Write “SQL,” “JSON,” and “CSV” in all capitals in prose. | Warning |  | Export the data as csv. | Export the data as CSV. | "SQL", "JSON", "CSV" are all capitals in prose. |
| Guideline |  |  | Write file extensions in lowercase. | Warning |  | Export the report as .CSV. | Export the report as .csv. | File extensions like .csv stay lowercase. |
| Guideline |  |  | Start each release-note item with a past-tense verb. | Warning |  | The report can now be exported. | Added report export. | Start each item with a past-tense verb ("Fixed", "Added"). |
| Guideline |  |  | Avoid first-person plural in release notes. | Warning |  | We fixed report exports. | Fixed report exports. | No first person plural. |
| Guideline |  |  | Do not write “we” in release notes. | Warning |  | We fixed report exports. | Fixed report exports. | Don't write "we". |
```