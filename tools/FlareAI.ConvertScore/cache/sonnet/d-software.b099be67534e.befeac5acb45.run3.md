```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Speak to the reader as you. | Warning |  | The user can restart the service from this page. | You can restart the service from this page. | Speak to the reader as "you". |
| Guideline |  |  | Use the phrase the user only in pages about managing other people's accounts. | Warning |  | The user must select Save before the service restarts. | You must select Save before the service restarts. | The phrase "the user" belongs only in pages about managing other people's accounts. |
| Guideline |  |  | Lead each topic with what the reader can do, not with what the screen contains. | Warning |  | This page shows the fields on the Deployments screen. | This page shows how to deploy your app from the Deployments screen. | Lead each topic with what the reader can do, not with what the screen contains. |
| Guideline |  |  | Use the present tense. | Warning |  | The service will restart. | The service restarts. | Use the present tense. |
| Guideline |  |  | Keep humour out of the product documentation. | Warning |  | Deployments are a piece of cake, so grab a coffee. | Deployments usually finish in under two minutes. | Keep it out of the product documentation. |
| Word | leverage | use |  | Warning |  | You can leverage the API to export logs. | You can use the API to export logs. | Write "use" where you might be tempted by "leverage". |
| Word | a number of | several |  | Warning | It says nothing. | A number of users reported errors. | Several users reported errors. | The phrase "a number of" says nothing; write "several" or give the number. |
| Word | in the event of | if |  | Warning |  | In the event of a failure, restart the node. | If the node fails, restart it. | Replace "in the event of" with "if". |
| Word | with the exception of | except |  | Warning |  | All nodes restart with the exception of the primary. | All nodes restart except the primary. | Replace "with the exception of" with "except". |
| Word | performant | fast |  | Error |  | This query is performant. | This query is fast. | Never write "performant"; say "fast" or give a measurement. |
| Word | whitelist | allow list |  | Error |  | Add the address to the whitelist. | Add the address to the allow list. | We say "allow list" and "deny list", never "whitelist" or "blacklist". |
| Word | blacklist | deny list |  | Error |  | Add the address to the blacklist. | Add the address to the deny list. | We say "allow list" and "deny list", never "whitelist" or "blacklist". |
| Word | master | primary |  | Warning |  | The master node accepts writes. | The primary node accepts writes. | Use "primary" and "replica" for database nodes; "master" and "slave" are not used. |
| Word | slave | replica |  | Warning |  | The slave node copies data from the primary. | The replica node copies data from the primary. | Use "primary" and "replica" for database nodes; "master" and "slave" are not used. |
| Guideline |  |  | Use execute only for database statements, and use run for scripts and commands. | Warning |  | Execute the script on the server. | Run the script on the server. | "Execute" is for database statements only; scripts and commands are "run". |
| Word | very | (delete) |  | Warning | They add no information. | This is a very fast query. | This is a fast query. | Drop "very", "really" and "actually"; they add no information. |
| Word | really | (delete) |  | Warning | They add no information. | This really improves speed. | This improves speed. | Drop "very", "really" and "actually"; they add no information. |
| Word | actually | (delete) |  | Warning | They add no information. | The service actually restarts. | The service restarts. | Drop "very", "really" and "actually"; they add no information. |
| Pattern | \band/or\b |  |  | Warning |  | Select the file and/or folder. | Select the file or folder. | Do not write "and/or". |
| Pattern | \bvs\b\.? | versus |  | Warning |  | Compare push vs. pull deployments. | Compare push versus pull deployments. | Spell out "versus"; do not write "vs" or "vs.". |
| Term | Cirrus forge, cirrus forge, CirrusForge | Cirrus Forge |  | Warning |  | Cirrus forge runs your builds. | Cirrus Forge runs your builds. | The platform is Cirrus Forge. |
| Term | Pipe Runner, Piperunner, Pipe runner | PipeRunner |  | Warning |  | Pipe Runner compiles your code. | PipeRunner compiles your code. | The build service is BuildKite-free and is called PipeRunner, one word. |
| Term | Key Vault Lite, Keyvault Lite, KeyVault lite, Keyvault lite | KeyVault Lite |  | Warning |  | Store tokens in Key Vault Lite. | Store tokens in KeyVault Lite. | The secrets store is KeyVault Lite. |
| Term | Github, github | GitHub |  | Warning |  | Push your changes to Github. | Push your changes to GitHub. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Gitlab, gitlab | GitLab |  | Warning |  | Connect your Gitlab account. | Connect your GitLab account. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | kubernetes | Kubernetes |  | Warning |  | Deploy the app to a kubernetes cluster. | Deploy the app to a Kubernetes cluster. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Postgresql, postgresql | PostgreSQL |  | Warning |  | Connect to the Postgresql database. | Connect to the PostgreSQL database. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | MacOS, macos, Macos | macOS |  | Warning |  | The agent runs on MacOS. | The agent runs on macOS. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Javascript, javascript | JavaScript |  | Warning |  | The SDK supports Javascript. | The SDK supports JavaScript. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | NPM, Npm | npm |  | Warning |  | Npm installs the dependencies. | npm installs the dependencies. | "npm" is always lowercase, even at the start of a sentence. |
| Word | click | select |  | Warning | Click assumes a mouse. | Click Save. | Select Save. | Tell readers to "select" things. |
| Word | type in | enter |  | Warning |  | Type in your password. | Enter your password. | Say "press" for keys and "enter" for text; do not say "type in". |
| Guideline |  |  | Use press for keys and enter for text. | Warning |  | Enter Ctrl+S to save the file. | Press Ctrl+S to save the file. | Say "press" for keys and "enter" for text; do not say "type in". |
| Guideline |  |  | Write key names with an initial capital. | Warning |  | Press the escape key to close the menu. | Press the Escape key to close the menu. | Write key names with an initial capital and join combinations with a plus sign, as in Ctrl+S. |
| Pattern | \b(Ctrl\|Alt\|Shift)\s?-\s?[A-Za-z0-9]\b |  |  | Warning |  | Press Ctrl-S to save. | Press Ctrl+S to save. | Write key names with an initial capital and join combinations with a plus sign, as in Ctrl+S. |
| Guideline |  |  | Format interface elements in bold. | Warning |  | Select the Save button. | Select the Save button with Save set in bold. | Interface elements are bold. |
| Guideline |  |  | Format file names, commands and values in code font. | Warning |  | Open config.yaml and set timeout to 30. | Open `config.yaml` and set `timeout` to `30`. | File names, commands and values are in code font. |
| Guideline |  |  | Limit a procedure to seven steps or fewer. | Warning |  | This procedure has eight steps. | This procedure has seven steps. | A procedure has no more than seven steps. |
| Guideline |  |  | Put the condition before the instruction. | Warning |  | Skip this step if you use SSO. | If you use SSO, skip this step. | Put the condition before the instruction: "If you use SSO, skip this step". |
| Word | log in | sign in |  | Error |  | Log in to the console. | Sign in to the console. | Say "sign in" and "sign out", never "log in", "log into" or "logout". |
| Word | log into | sign in to |  | Error |  | Log into the console. | Sign in to the console. | Say "sign in" and "sign out", never "log in", "log into" or "logout". |
| Word | logout | sign out |  | Error |  | Select Logout to end the session. | Select Sign out to end the session. | Say "sign in" and "sign out", never "log in", "log into" or "logout". |
| Guideline |  |  | Use sentence case in headings. | Warning |  | Configure Your Deployment Settings | Configure your deployment settings | Use sentence case in headings. |
| Guideline |  |  | Leave end punctuation off headings. | Warning |  | Configure your deployment settings. | Configure your deployment settings | Headings have no end punctuation. |
| Guideline |  |  | Introduce a list with a full sentence. | Warning |  | Supported regions: | The following regions are supported: | Introduce a list with a full sentence. |
| Guideline |  |  | Use the serial comma. | Warning |  | Select the app, region and plan. | Select the app, region, and plan. | Use the serial comma. |
| Pattern | \b\d+(KB\|MB\|GB\|ms)\b |  |  | Warning |  | The limit is 4GB. | The limit is 4 GB. | Put a space between a number and its unit: 4 GB, 200 ms. |
| Guideline |  |  | Use KB, MB and GB for sizes, and never write Gb for gigabytes. | Error |  | The file is 4 Gb. | The file is 4 GB. | Use the binary-free forms KB, MB and GB; never write "Gb" when you mean gigabytes. |
| Pattern | \b\d{1,2}/\d{1,2}/\d{2,4}\b |  |  | Error |  | The release shipped on 3/4/26. | The release shipped on 2026-03-04. | Dates are written in ISO form, 2026-03-04, never 3/4/26. |
| Guideline |  |  | Give times in UTC using the 24-hour clock. | Warning |  | The job runs at 21:00 local time. | The job runs at 21:00 UTC. | Give times in UTC with the 24-hour clock and no "am" or "pm". |
| Pattern | \b\d{1,2}(:\d{2})?\s?([aApP][mM])\b |  |  | Warning |  | The job runs at 9:00 pm. | The job runs at 21:00 UTC. | Give times in UTC with the 24-hour clock and no "am" or "pm". |
| Pattern | \b\d{5,}\b |  |  | Warning |  | The limit is 10000 requests. | The limit is 10,000 requests. | Write thousands with a comma: 10,000. |
| Pattern | (^\|\s)% |  |  | Warning |  | Select the % column. | Select the percentage column. | Do not use the % sign without a number, and do not leave a space before it. |
| Pattern | \d\s% |  |  | Warning |  | Usage is above 80 %. | Usage is above 80%. | Do not use the % sign without a number, and do not leave a space before it. |
| Pattern | ! |  |  | Warning |  | Your deployment is live! | Your deployment is live. | No exclamation marks. |
| Pattern | \.\s{2,}[A-Za-z] |  |  | Warning |  | Save the file.  Close the editor. | Save the file. Close the editor. | One space after a full stop. |
| Guideline |  |  | Write and instead of an ampersand in running text. | Warning |  | Select the app & region. | Select the app and region. | Do not use ampersands in running text. |
| Pattern | ; |  |  | Warning |  | The build failed; check the log. | The build failed. Check the log. | Avoid semicolons; write two sentences. |
| Pattern | \be\.g\. | for example |  | Warning |  | Use a region, e.g. eu-west. | Use a region, for example eu-west. | Write "for example" and "that is" in place of "e.g." and "i.e.". |
| Pattern | \bi\.e\. | that is |  | Warning |  | Use the primary node, i.e. the writer. | Use the primary node, that is the writer. | Write "for example" and "that is" in place of "e.g." and "i.e.". |
| Guideline |  |  | Begin each release note entry with a past-tense verb. | Warning |  | Fixes a crash on startup. | Fixed a crash on startup. | In release notes, begin each entry with a past-tense verb. |
| Guideline |  |  | Use we only in release notes, and elsewhere make the product or the reader the subject. | Warning |  | We restart the service after an upgrade. | The service restarts after an upgrade. | In release notes only, you may write "we"; elsewhere the product or the reader is the subject. |
| Guideline |  |  | Never describe a fix as minor. | Error |  | Fixed a minor display bug. | Fixed a display bug. | Never describe a fix as "minor". |
```