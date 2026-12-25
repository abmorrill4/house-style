```
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Speak to the reader as "you". | Warning |  | The administrator should select Save to continue. | You select Save to continue. | Speak to the reader as "you". |
| Guideline |  |  | Avoid "the user" except in pages about managing other people's accounts. | Warning |  | The user selects Save to continue. | You select Save to continue. | The phrase "the user" belongs only in pages about managing other people's accounts. |
| Guideline |  |  | Lead each topic with what the reader can do, not with what the screen contains. | Warning |  | The Settings page contains a list of build options. | You can change build options on the Settings page. | Lead each topic with what the reader can do, not with what the screen contains. |
| Guideline |  |  | Use the present tense. | Warning |  | The service will restart. | The service restarts. | Use the present tense. |
| Guideline |  |  | Keep humour out of the product documentation. | Warning |  | The cache is quick, unlike my morning coffee. | The cache speeds up repeated builds. | Keep it out of the product documentation. |
| Word | leverage | use |  | Warning |  | You can leverage the cache to speed up builds. | You can use the cache to speed up builds. | Write "use" where you might be tempted by "leverage". |
| Word | a number of | several |  | Warning | It says nothing. | A number of nodes restart. | Several nodes restart. | The phrase "a number of" says nothing; write "several" or give the number. |
| Word | in the event of | if |  | Warning |  | In the event of an error, retry the build. | If an error occurs, retry the build. | Replace "in the event of" with "if". |
| Word | with the exception of | except |  | Warning |  | All nodes restart with the exception of the primary. | All nodes restart except the primary. | Replace "with the exception of" with "except". |
| Word | performant | fast |  | Error |  | The new cache is performant. | The new cache is fast. | Never write "performant"; say "fast" or give a measurement. |
| Word | whitelist | allow list |  | Error |  | Add the address to the whitelist. | Add the address to the allow list. | We say "allow list" and "deny list", never "whitelist" or "blacklist". |
| Word | blacklist | deny list |  | Error |  | Add the address to the blacklist. | Add the address to the deny list. | We say "allow list" and "deny list", never "whitelist" or "blacklist". |
| Word | master | primary |  | Warning |  | Connect to the master node. | Connect to the primary node. | Use "primary" and "replica" for database nodes; "master" and "slave" are not used. |
| Word | slave | replica |  | Warning |  | Connect to the slave node. | Connect to the replica node. | Use "primary" and "replica" for database nodes; "master" and "slave" are not used. |
| Guideline |  |  | Use "execute" only for database statements, and use "run" for scripts and commands. | Warning |  | Execute the script to start the build. | Run the script to start the build. | "Execute" is for database statements only; scripts and commands are "run". |
| Word | very | (delete) |  | Warning | They add no information. | The build is very slow. | The build is slow. | Drop "very", "really" and "actually"; they add no information. |
| Word | really | (delete) |  | Warning | They add no information. | The build is really slow. | The build is slow. | Drop "very", "really" and "actually"; they add no information. |
| Word | actually | (delete) |  | Warning | They add no information. | The build actually failed. | The build failed. | Drop "very", "really" and "actually"; they add no information. |
| Pattern | and/or |  |  | Warning |  | Select the file and/or the folder. | Select the file or the folder. | Do not write "and/or". |
| Pattern | \bvs\b\.? | versus |  | Warning |  | Compare cache vs. no cache. | Compare cache versus no cache. | Spell out "versus"; do not write "vs" or "vs.". |
| Term | CirrusForge, Cirrus forge, cirrus forge | Cirrus Forge |  | Warning |  | Cirrus forge hosts your builds. | Cirrus Forge hosts your builds. | The platform is Cirrus Forge. |
| Term | Pipe Runner, Piperunner, Pipe-Runner | PipeRunner |  | Warning |  | Pipe Runner starts after each commit. | PipeRunner starts after each commit. | The build service is BuildKite-free and is called PipeRunner, one word. |
| Term | Key Vault Lite, Keyvault Lite, KeyVault lite | KeyVault Lite |  | Warning |  | Store the token in Key Vault Lite. | Store the token in KeyVault Lite. | The secrets store is KeyVault Lite. |
| Term | Github, github | GitHub |  | Warning |  | Push the code to Github. | Push the code to GitHub. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Gitlab, gitlab | GitLab |  | Warning |  | Connect your Gitlab account. | Connect your GitLab account. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | kubernetes | Kubernetes |  | Warning |  | Deploy the app to a kubernetes cluster. | Deploy the app to a Kubernetes cluster. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Postgresql, postgresql | PostgreSQL |  | Warning |  | Connect to the Postgresql database. | Connect to the PostgreSQL database. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | macos, Macos | macOS |  | Warning |  | The agent runs on macos. | The agent runs on macOS. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Javascript, javascript | JavaScript |  | Warning |  | Write the hook in Javascript. | Write the hook in JavaScript. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Guideline |  |  | Write npm in lowercase, even at the start of a sentence. | Warning |  | Npm installs the package. | npm installs the package. | "npm" is always lowercase, even at the start of a sentence. |
| Word | click | select |  | Warning | Click assumes a mouse. | Click Save to continue. | Select Save to continue. | Tell readers to "select" things. |
| Guideline |  |  | Use "press" for keys and "enter" for text. | Warning |  | Enter Ctrl+S to save the file. | Press Ctrl+S to save the file. | Say "press" for keys and "enter" for text; do not say "type in". |
| Word | type in | enter |  | Warning |  | Type in the host name. | Enter the host name. | Say "press" for keys and "enter" for text; do not say "type in". |
| Guideline |  |  | Write key names with an initial capital and join combinations with a plus sign. | Warning |  | Press ctrl-s to save. | Press Ctrl+S to save. | Write key names with an initial capital and join combinations with a plus sign, as in Ctrl+S. |
| Guideline |  |  | Format interface elements in bold. | Warning |  | Select Save (shown in plain text). | Select Save (shown in bold). | Interface elements are bold. |
| Guideline |  |  | Format file names, commands and values in code font. | Warning |  | Open config.yaml in your editor. | Open `config.yaml` in your editor. | File names, commands and values are in code font. |
| Guideline |  |  | Keep procedures to seven steps or fewer. | Warning |  | This procedure has eight steps. | This procedure has seven steps. | A procedure has no more than seven steps. |
| Guideline |  |  | Put the condition before the instruction. | Warning |  | Skip this step if you use SSO. | If you use SSO, skip this step. | Put the condition before the instruction: "If you use SSO, skip this step". |
| Guideline |  |  | Test every procedure on a clean account before you publish it. | Warning |  | We published the procedure without testing it. | We tested the procedure on a clean account before publishing it. | Test every one on a clean account before you publish it. |
| Word | log in | sign in |  | Error |  | Log in to the console. | Sign in to the console. | Say "sign in" and "sign out", never "log in", "log into" or "logout". |
| Word | log into | sign in to |  | Error |  | Log into the console. | Sign in to the console. | Say "sign in" and "sign out", never "log in", "log into" or "logout". |
| Word | logout | sign out |  | Error |  | Select the logout button. | Select the sign out button. | Say "sign in" and "sign out", never "log in", "log into" or "logout". |
| Guideline |  |  | Use sentence case in headings. | Warning |  | Heading text: Configure The Build Cache | Heading text: Configure the build cache | Use sentence case in headings. |
| Guideline |  |  | Leave end punctuation off headings. | Warning |  | Heading text: Configure the build cache. | Heading text: Configure the build cache | Headings have no end punctuation. |
| Guideline |  |  | Write headings that make sense on their own. | Warning |  | Heading text: Next steps | Heading text: Configure the build cache | Headings are what the search result shows, so they have to stand alone. |
| Guideline |  |  | Introduce a list with a full sentence. | Warning |  | Required settings: | Set the following required settings. | Introduce a list with a full sentence. |
| Guideline |  |  | Use the serial comma. | Warning |  | Install Node, Git and Docker. | Install Node, Git, and Docker. | Use the serial comma. |
| Pattern | \b\d+(?:KB\|MB\|GB\|ms)\b |  |  | Warning |  | The server needs 4GB of memory. | The server needs 4 GB of memory. | Put a space between a number and its unit: 4 GB, 200 ms. |
| Guideline |  |  | Use the forms KB, MB and GB for data sizes. | Warning |  | The file is 20 kilobytes. | The file is 20 KB. | Use the binary-free forms KB, MB and GB; never write "Gb" when you mean gigabytes. |
| Guideline |  |  | Write GB, not Gb, when you mean gigabytes. | Error |  | The disk holds 8 Gb of data. | The disk holds 8 GB of data. | Use the binary-free forms KB, MB and GB; never write "Gb" when you mean gigabytes. |
| Guideline |  |  | Write dates in ISO form, such as 2026-03-04. | Error |  | The release shipped on March 4, 2026. | The release shipped on 2026-03-04. | Dates are written in ISO form, 2026-03-04, never 3/4/26. |
| Pattern | \b\d{1,2}/\d{1,2}/\d{2,4}\b |  |  | Error |  | The release shipped on 3/4/26. | The release shipped on 2026-03-04. | Dates are written in ISO form, 2026-03-04, never 3/4/26. |
| Guideline |  |  | Give times in UTC using the 24-hour clock. | Warning |  | The job runs at 21:00 Pacific time. | The job runs at 21:00 UTC. | Give times in UTC with the 24-hour clock and no "am" or "pm". |
| Pattern | \b\d{1,2}(?::\d{2})?\s?(?:am\|pm\|AM\|PM)\b |  |  | Warning |  | The job runs at 9 pm UTC. | The job runs at 21:00 UTC. | Give times in UTC with the 24-hour clock and no "am" or "pm". |
| Pattern | \b\d{5,}\b |  |  | Warning |  | The limit is 10000 requests. | The limit is 10,000 requests. | Write thousands with a comma: 10,000. |
| Guideline |  |  | Use the % sign only after a number. | Warning |  | Increase the % to improve speed. | Increase the percentage to improve speed. | Do not use the % sign without a number, and do not leave a space before it. |
| Pattern | \d\s% |  |  | Warning |  | Usage is above 80 %. | Usage is above 80%. | Do not use the % sign without a number, and do not leave a space before it. |
| Pattern | ! |  |  | Warning |  | Your build is ready! | Your build is ready. | No exclamation marks. |
| Pattern | \.\s{2,} |  |  | Warning |  | Save the file.  Then close it. | Save the file. Then close it. | One space after a full stop. |
| Guideline |  |  | Write "and" instead of an ampersand in running text. | Warning |  | Install Node & Git. | Install Node and Git. | Do not use ampersands in running text. |
| Pattern | ; |  |  | Warning |  | Save the file; close the editor. | Save the file. Close the editor. | Avoid semicolons; write two sentences. |
| Pattern | \be\.g\. | for example |  | Warning |  | Use a cache, e.g. a build cache. | Use a cache, for example a build cache. | Write "for example" and "that is" in place of "e.g." and "i.e.". |
| Pattern | \bi\.e\. | that is |  | Warning |  | Use the primary node, i.e. the writer. | Use the primary node, that is the writer. | Write "for example" and "that is" in place of "e.g." and "i.e.". |
| Guideline |  |  | Begin each release note entry with a past-tense verb. | Warning |  | Fixes a crash in the build cache. | Fixed a crash in the build cache. | In release notes, begin each entry with a past-tense verb. |
| Guideline |  |  | Use "we" only in release notes. | Warning |  | We restart the service when you save the settings. | The service restarts when you save the settings. | In release notes only, you may write "we"; elsewhere the product or the reader is the subject. |
| Guideline |  |  | Avoid describing a fix as "minor". | Error |  | Made a minor fix to the build cache. | Fixed a crash in the build cache. | Never describe a fix as "minor". |
```