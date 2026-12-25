```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Use select in procedures and allow click in video scripts. | Warning |  | Click the Save button to save the changes. | Select the Save button to save the changes. | In procedures, use "select". |
| Guideline |  |  | Use press only for physical keys. | Warning |  | Press the Save button. | Select the Save button. | "Press" is only for physical keys. |
| Guideline |  |  | Never use press for an on-screen button. | Error |  | Press the Save button. | Select the Save button. | Never "press" an on-screen button. |
| Guideline |  |  | Treat data as singular in UI text, but allow the plural in research reports. | Warning |  | The data are ready. | The data is ready. | Don't use "data" as a plural in UI text ("the data is", not "the data are"). |
| Guideline |  |  | Avoid kill except when quoting a command. | Warning |  | Kill the process to stop it. | Run the command `kill -9` to stop the process. | Avoid "kill" everywhere except when quoting a command such as `kill -9`. |
| Guideline |  |  | Use lowercase dashboard unless it is part of a customer-visible dashboard name. | Warning |  | Open the Dashboard. | Open the dashboard. | "Dashboard" is lowercase unless it's part of the name of a dashboard the customer sees, such as Revenue Dashboard. |
| Guideline |  |  | Use customer in marketing and release notes, and use client in API docs for the calling program. | Warning |  | The client can explore our new features. | The customer can explore our new features. | Say "customer" in marketing and release notes. |
| Guideline |  |  | Use client in API docs when referring to the calling program. | Warning |  | The customer sends a request to the API. | The client sends a request to the API. | In API docs, say "client" when you mean the calling program. |
| Guideline |  |  | Avoid currently in help topics. | Warning | Help topics go out of date. | The feature is currently available. | The feature is available. | Don't write "currently", "now" or "new" in help topics, because they go out of date. |
| Guideline |  |  | Avoid now in help topics. | Warning | Help topics go out of date. | You can now export the report. | You can export the report. | Don't write "currently", "now" or "new" in help topics, because they go out of date. |
| Guideline |  |  | Avoid new in help topics, but allow it in release notes. | Warning | Help topics go out of date. | Help topic: Try the new export feature. | Release note: Added a new export feature. | Don't write "currently", "now" or "new" in help topics, because they go out of date. Release notes can use "new". |
| Guideline |  |  | Never use just to mean only or simply, but allow it in Just-in-time. | Error |  | You can just select Save. | You can select Save. | Never write "just" to mean "only" or "simply". |
| Guideline |  |  | Use via only in API docs; elsewhere, use through or by using. | Warning |  | Access the report via the menu. | Access the report through the menu. | "Via" is fine in API docs. |
| Word | Allow you to | you can |  | Warning |  | This setting will allow you to export reports. | This setting means you can export reports. | "Allow you to" — rewrite to "you can". |
| Guideline |  |  | Use turn on for settings. | Warning |  | Enable the setting. | Turn on the setting. | Use "turn on" and "turn off" for settings. |
| Guideline |  |  | Use turn off for settings. | Warning |  | Disable the setting. | Turn off the setting. | Use "turn on" and "turn off" for settings. |
| Guideline |  |  | Use enable and disable only when describing API parameters. | Warning |  | Enable the setting. | Turn on the setting. | "Enable" and "disable" are OK only when describing API parameters. |
| Guideline |  |  | Avoid etc. in UI text. | Warning |  | Choose a file, folder, etc. | Choose a file or folder. | Don't use "etc." in UI text. |
| Term | back-end, back end | backend |  | Warning |  | The back-end stores the results. | The backend stores the results. | "Backend" and "frontend" are one word, no hyphen, everywhere. |
| Term | front-end, front end | frontend |  | Warning |  | The front-end displays the results. | The frontend displays the results. | "Backend" and "frontend" are one word, no hyphen, everywhere. |
| Guideline |  |  | Hyphenate real-time before a noun and write real time as two words after it. | Warning |  | The data is updated in real-time. | The data is updated in real time. | "Real-time" is hyphenated before a noun ("real-time alerts") and open after it ("updated in real time"). |
| Term | Lumen IQ, lumenIQ | LumenIQ |  | Error |  | Lumen IQ is the assistant. | LumenIQ is the assistant. | LumenIQ is the assistant. |
| Guideline |  |  | Keep the package name lumeniq lowercase in code samples. | Error |  | Install the LumenIQ package. | Install the `lumeniq` package. | In code samples the package name `lumeniq` stays lowercase. |
| Term | Data studio, Datastudio, DataStudio | Data Studio |  | Warning |  | Open Data studio to edit the report. | Open Data Studio to edit the report. | Data Studio (two words, both capitals) is the editor. |
| Term | Webhook, web hook, web-hook | webhook |  | Warning |  | Configure the Webhook. | Configure the webhook. | "webhook" is one lowercase word. |
| Guideline |  |  | Write SQL, JSON, and CSV in all capitals in prose. | Warning |  | Export the report as Json. | Export the report as JSON. | "SQL", "JSON", "CSV" are all capitals in prose. |
| Pattern | \.[A-Z][A-Za-z0-9]* |  |  | Warning |  | Upload the report.CSV file. | Upload the report.csv file. | File extensions like .csv stay lowercase. |
| Guideline |  |  | Start each release-note item with a past-tense verb. | Warning |  | The export feature is improved. | Improved the export feature. | Start each item with a past-tense verb ("Fixed", "Added"). |
| Guideline |  |  | Avoid first-person plural in release notes. | Warning |  | We fixed the export issue. | Fixed the export issue. | No first person plural. |
| Guideline |  |  | Do not write we in release notes. | Warning |  | We fixed the export issue. | Fixed the export issue. | Don't write "we". |
```