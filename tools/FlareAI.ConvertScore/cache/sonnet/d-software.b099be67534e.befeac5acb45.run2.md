```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Address the reader as "you". | Warning |  | The user can restart the service from the console. | You can restart the service from the console. | Speak to the reader as "you". |
| Guideline |  |  | Avoid "the user" except in pages about managing other people's accounts. | Warning |  | The user selects Save. | You select Save. | The phrase "the user" belongs only in pages about managing other people's accounts. |
| Guideline |  |  | Lead each topic with what the reader can do, not with what the screen contains. | Warning |  | The Deployments screen contains a list and three buttons. | You can roll back a deployment from the Deployments screen. | Lead each topic with what the reader can do, not with what the screen contains. |
| Guideline |  |  | Use the present tense. | Warning |  | The service will restart after you save. | The service restarts after you save. | Use the present tense. |
| Guideline |  |  | Keep humour out of the product documentation. | Warning |  | Restart the service, because even servers need a nap. | Restart the service. | Keep it out of the product documentation. |
| Word | leverage | use |  | Warning |  | You can leverage the cache to speed up builds. | You can use the cache to speed up builds. | Write "use" where you might be tempted by "leverage". |
| Word | a number of | several |  | Warning | The phrase says nothing. | A number of nodes failed the check. | Several nodes failed the check. | The phrase "a number of" says nothing; write "several" or give the number. |
| Word | in the event of | if |  | Warning |  | Restart the node in the event of a failure. | Restart the node if it fails. | Replace "in the event of" with "if". |
| Word | with the exception of | except |  | Warning |  | All nodes restart with the exception of the primary. | All nodes restart except the primary. | Replace "with the exception of" with "except". |
| Word | performant | fast |  | Error |  | This query is more performant than the old one. | This query is faster than the old one. | Never write "performant"; say "fast" or give a measurement. |
| Word | whitelist | allow list |  | Error |  | Add the address to the whitelist. | Add the address to the allow list. | We say "allow list" and "deny list", never "whitelist" or "blacklist". |
| Word | blacklist | deny list |  | Error |  | Add the address to the blacklist. | Add the address to the deny list. | We say "allow list" and "deny list", never "whitelist" or "blacklist". |
| Word | master | primary |  | Warning |  | Connect to the master node. | Connect to the primary node. | Use "primary" and "replica" for database nodes; "master" and "slave" are not used. |
| Word | slave | replica |  | Warning |  | Connect to the slave node. | Connect to the replica node. | Use "primary" and "replica" for database nodes; "master" and "slave" are not used. |
| Guideline |  |  | Use "execute" only for database statements, and "run" for scripts and commands. | Warning |  | Execute the script from the shell. | Run the script from the shell. | "Execute" is for database statements only; scripts and commands are "run". |
| Word | very | (delete) |  | Warning | They add no information. | The build is very slow. | The build is slow. | Drop "very", "really" and "actually"; they add no information. |
| Word | really | (delete) |  | Warning | They add no information. | The cache is really large. | The cache is large. | Drop "very", "really" and "actually"; they add no information. |
| Word | actually | (delete) |  | Warning | They add no information. | The job actually failed. | The job failed. | Drop "very", "really" and "actually"; they add no information. |
| Pattern | \band/or\b |  |  | Warning |  | Select a file and/or a folder. | Select a file or a folder. | Do not write "and/or". |
| Pattern | \bvs\b\.? | versus |  | Warning |  | Compare speed vs. cost. | Compare speed versus cost. | Spell out "versus"; do not write "vs" or "vs.". |
| Term | Cirrus forge, cirrus forge, CirrusForge | Cirrus Forge |  | Warning |  | Cirrus forge runs your builds. | Cirrus Forge runs your builds. | The platform is Cirrus Forge. |
| Term | Piperunner, Pipe Runner | PipeRunner |  | Warning |  | Pipe Runner builds your code. | PipeRunner builds your code. | The build service is BuildKite-free and is called PipeRunner, one word. |
| Term | Keyvault Lite, Key Vault Lite, KeyVault lite | KeyVault Lite |  | Warning |  | Store tokens in Keyvault Lite. | Store tokens in KeyVault Lite. | The secrets store is KeyVault Lite. |
| Term | Github, github | GitHub |  | Warning |  | Connect your Github account. | Connect your GitHub account. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Gitlab, gitlab | GitLab |  | Warning |  | Connect your Gitlab account. | Connect your GitLab account. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | kubernetes | Kubernetes |  | Warning |  | Deploy to a kubernetes cluster. | Deploy to a Kubernetes cluster. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Postgresql, postgresql | PostgreSQL |  | Warning |  | Connect to a Postgresql database. | Connect to a PostgreSQL database. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | MacOS, macos, Macos | macOS |  | Warning |  | The agent runs on MacOS. | The agent runs on macOS. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Javascript, javascript | JavaScript |  | Warning |  | Write the hook in Javascript. | Write the hook in JavaScript. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | NPM, Npm | npm |  | Warning |  | NPM installs the package. | npm installs the package. | "npm" is always lowercase, even at the start of a sentence. |
| Word | click | select |  | Warning | Click assumes a mouse. | Then click Save. | Then select Save. | Tell readers to "select" things. |
| Word | type in |  |  | Warning |  | Then type in your password. | Then enter your password. | Say "press" for keys and "enter" for text; do not say "type in". |
| Guideline |  |  | Use "press" for keys and "enter" for text. | Warning |  | Enter Ctrl+S to save the file. | Press Ctrl+S to save the file. | Say "press" for keys and "enter" for text; do not say "type in". |
| Guideline |  |  | Write key names with an initial capital and join combinations with a plus sign. | Warning |  | Press ctrl-s to save. | Press Ctrl+S to save. | Write key names with an initial capital and join combinations with a plus sign, as in Ctrl+S. |
| Guideline |  |  | Format interface elements in bold. | Warning |  | Select the Save button. | Select the **Save** button. | Interface elements are bold. |
| Guideline |  |  | Format file names, commands and values in code font. | Warning |  | Open config.yaml and set the value to 30. | Open `config.yaml` and set the value to `30`. | File names, commands and values are in code font. |
| Guideline |  |  | Limit each procedure to seven steps or fewer. | Warning |  | A procedure with ten numbered steps. | A procedure with six numbered steps. | A procedure has no more than seven steps. |
| Guideline |  |  | Put the condition before the instruction. | Warning |  | Skip this step if you use SSO. | If you use SSO, skip this step. | Put the condition before the instruction: "If you use SSO, skip this step". |
| Word | log in | sign in |  | Error |  | You must log in before you continue. | You must sign in before you continue. | Say "sign in" and "sign out", never "log in", "log into" or "logout". |
| Word | log into | sign in to |  | Error |  | To log into the console, enter your email address. | To sign in to the console, enter your email address. | Say "sign in" and "sign out", never "log in", "log into" or "logout". |
| Word | logout | sign out |  | Error |  | Select logout to end the session. | Select sign out to end the session. | Say "sign in" and "sign out", never "log in", "log into" or "logout". |
| Guideline |  |  | Use sentence case in headings. | Warning |  | Configure Your Log Drain | Configure your log drain | Use sentence case in headings. |
| Guideline |  |  | Leave end punctuation off headings. | Warning |  | Configure your log drain. | Configure your log drain | Headings have no end punctuation. |
| Guideline |  |  | Introduce a list with a full sentence. | Warning |  | Prerequisites: | Before you start, make sure you have the following items: | Introduce a list with a full sentence. |
| Guideline |  |  | Use the serial comma. | Warning |  | Select GitHub, GitLab and Bitbucket. | Select GitHub, GitLab, and Bitbucket. | Use the serial comma. |
| Pattern | \b\d+(KB\|MB\|GB\|ms)\b |  |  | Warning |  | The limit is 4GB per node. | The limit is 4 GB per node. | Put a space between a number and its unit: 4 GB, 200 ms. |
| Guideline |  |  | Use the forms KB, MB and GB for data sizes. | Warning |  | The archive is 4 gigs. | The archive is 4 GB. | Use the binary-free forms KB, MB and GB; never write "Gb" when you mean gigabytes. |
| Guideline |  |  | Write GB, not Gb, when you mean gigabytes. | Error |  | The disk holds 40 Gb of data. | The disk holds 40 GB of data. | Use the binary-free forms KB, MB and GB; never write "Gb" when you mean gigabytes. |
| Guideline |  |  | Write dates in ISO form, such as 2026-03-04. | Error |  | Released on March 4, 2026. | Released on 2026-03-04. | Dates are written in ISO form, 2026-03-04, never 3/4/26. |
| Pattern | \b\d{1,2}/\d{1,2}/\d{2,4}\b |  |  | Error |  | Released on 3/4/26. | Released on 2026-03-04. | Dates are written in ISO form, 2026-03-04, never 3/4/26. |
| Guideline |  |  | Give times in UTC using the 24-hour clock. | Warning |  | Backups run at 9:00 local time. | Backups run at 09:00 UTC. | Give times in UTC with the 24-hour clock and no "am" or "pm". |
| Pattern | \b\d{1,2}(:\d{2})?\s?([AaPp][Mm])\b |  |  | Warning |  | Backups run at 9pm UTC. | Backups run at 21:00 UTC. | Give times in UTC with the 24-hour clock and no "am" or "pm". |
| Pattern | \b\d{5,}\b |  |  | Warning |  | Allow up to 10000 requests. | Allow up to 10,000 requests. | Write thousands with a comma: 10,000. |
| Guideline |  |  | Use the % sign only after a number. | Warning |  | Set the threshold to a % of disk. | Set the threshold to 80% of disk. | Do not use the % sign without a number, and do not leave a space before it. |
| Pattern | \d\s% |  |  | Warning |  | Disk use is above 80 %. | Disk use is above 80%. | Do not use the % sign without a number, and do not leave a space before it. |
| Pattern | ! |  |  | Warning |  | The build is ready! | The build is ready. | No exclamation marks. |
| Pattern | \.\s{2,} |  |  | Warning |  | Save the file.  Close the editor. | Save the file. Close the editor. | One space after a full stop. |
| Guideline |  |  | Avoid ampersands in running text. | Warning |  | Select the build & deploy options. | Select the build and deploy options. | Do not use ampersands in running text. |
| Pattern | ; |  |  | Warning |  | The job failed; restart it. | The job failed. Restart it. | Avoid semicolons; write two sentences. |
| Pattern | \be\.g\. | for example |  | Warning |  | Use a common port, e.g. 8080. | Use a common port, for example 8080. | Write "for example" and "that is" in place of "e.g." and "i.e.". |
| Pattern | \bi\.e\. | that is |  | Warning |  | Use the default port, i.e. 8080. | Use the default port, that is 8080. | Write "for example" and "that is" in place of "e.g." and "i.e.". |
| Guideline |  |  | Begin each release note entry with a past-tense verb. | Warning |  | Fix for a crash in the log drain. | Fixed a crash in the log drain. | In release notes, begin each entry with a past-tense verb. |
| Guideline |  |  | Avoid "we" outside release notes, and make the product or the reader the subject. | Warning |  | We restart the service after you save. | The service restarts after you save. | In release notes only, you may write "we"; elsewhere the product or the reader is the subject. |
| Guideline |  |  | Avoid describing a fix as "minor". | Error |  | Fixed a minor crash in the log drain. | Fixed a crash in the log drain. | Never describe a fix as "minor". |
```