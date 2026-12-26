```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Address the reader as you, except when writing about managing other people's accounts. | Warning |  | The user can restart your service. | You can restart your service. | Speak to the reader as "you". |
| Guideline |  |  | Lead each topic with what the reader can do, not what the screen contains. | Warning |  | The dashboard contains a restart button. | You can restart the service from the dashboard. | Lead each topic with what the reader can do, not with what the screen contains. |
| Guideline |  |  | Write in the present tense. | Warning |  | The service will restart. | The service restarts. | Use the present tense. |
| Guideline |  |  | Keep humour out of product documentation. | Warning |  | The service takes a coffee break during deployment. | The service pauses during deployment. | Keep it out of the product documentation. |
| Word | leverage | use |  | Warning |  | Leverage the API to create a project. | Use the API to create a project. | Write "use" where you might be tempted by "leverage". |
| Word | a number of | several |  | Warning |  | A number of projects are available. | Several projects are available. | The phrase "a number of" says nothing; write "several" or give the number. |
| Word | in the event of | if |  | Warning |  | In the event of an error, restart the service. | If an error occurs, restart the service. | Replace "in the event of" with "if". |
| Word | with the exception of | except |  | Warning |  | All projects with the exception of the archived one are active. | All projects except the archived one are active. | Replace "with the exception of" with "except". |
| Word | performant | fast |  | Error |  | The service is performant. | The service is fast. | Never write "performant"; say "fast" or give a measurement. |
| Word | whitelist | allow list |  | Error |  | Add the address to the whitelist. | Add the address to the allow list. | We say "allow list" and "deny list", never "whitelist" or "blacklist". |
| Word | blacklist | deny list |  | Error |  | Add the address to the blacklist. | Add the address to the deny list. | We say "allow list" and "deny list", never "whitelist" or "blacklist". |
| Word | master | primary |  | Error |  | The master database node is unavailable. | The primary database node is unavailable. | Use "primary" and "replica" for database nodes; "master" and "slave" are not used. |
| Word | slave | replica |  | Error |  | The slave database node is unavailable. | The replica database node is unavailable. | Use "primary" and "replica" for database nodes; "master" and "slave" are not used. |
| Guideline |  |  | Use execute only for database statements; use run for scripts and commands. | Warning |  | Execute the deployment script. | Run the deployment script. | "Execute" is for database statements only; scripts and commands are "run". |
| Word | very | (delete) |  | Warning | They add no information. | The service is very fast. | The service is fast. | Drop "very", "really" and "actually"; they add no information. |
| Word | really | (delete) |  | Warning | They add no information. | The service is really fast. | The service is fast. | Drop "very", "really" and "actually"; they add no information. |
| Word | actually | (delete) |  | Warning | They add no information. | The service is actually fast. | The service is fast. | Drop "very", "really" and "actually"; they add no information. |
| Word | and/or |  |  | Warning |  | Select A and/or B. | Select A or B. | Do not write "and/or". |
| Pattern | \bvs\.?(?=\s|$|[,;:]) | versus |  | Warning |  | Choose A vs. B. | Choose A versus B. | Spell out "versus"; do not write "vs" or "vs.". |
| Term | CirrusForge, cirrus forge, Cirrus forge | Cirrus Forge |  | Warning |  | CirrusForge runs your workloads. | Cirrus Forge runs your workloads. | The platform is Cirrus Forge. |
| Term | BuildKite Free, Buildkite-free, buildkite-free | BuildKite-free |  | Warning |  | Buildkite-free builds your project. | BuildKite-free builds your project. | The build service is BuildKite-free and is called PipeRunner, one word. |
| Term | Pipe Runner, Piperunner, pipeRunner | PipeRunner |  | Warning |  | Pipe Runner builds your project. | PipeRunner builds your project. | The build service is BuildKite-free and is called PipeRunner, one word. |
| Term | Key Vault Lite, Keyvault Lite, KeyVault lite | KeyVault Lite |  | Warning |  | Store the secret in Key Vault Lite. | Store the secret in KeyVault Lite. | The secrets store is KeyVault Lite. |
| Term | Github, github | GitHub |  | Warning |  | GitHub hosts the repository. | GitHub hosts the repository. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Gitlab, gitlab | GitLab |  | Warning |  | GitLab hosts the repository. | GitLab hosts the repository. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Kubernetes, kubernetes | Kubernetes |  | Warning |  | Kubernetes runs the service. | Kubernetes runs the service. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Postgresql, postgresql | PostgreSQL |  | Warning |  | PostgreSQL stores the data. | PostgreSQL stores the data. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | MacOS, MACOS, macos | macOS |  | Warning |  | The tool runs on MacOS. | The tool runs on macOS. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Javascript, javascript | JavaScript |  | Warning |  | The example uses Javascript. | The example uses JavaScript. | Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Npm, NPM | npm |  | Warning |  | Npm installs the package. | npm installs the package. | "npm" is always lowercase, even at the start of a sentence. |
| Guideline |  |  | Keep npm lowercase, even at the start of a sentence. | Warning |  | Npm installs the package. | npm installs the package. | "npm" is always lowercase, even at the start of a sentence. |
| Guideline |  |  | Tell readers to select interface elements rather than click them. | Warning |  | Click Save to update the project. | Select Save to update the project. | Tell readers to "select" things. |
| Word | type in | enter |  | Warning |  | Type in your password. | Enter your password. | Say "press" for keys and "enter" for text; do not say "type in". |
| Guideline |  |  | Say press for keys and enter for text. | Warning |  | Type the password and click Save. | Enter the password and select Save. | Say "press" for keys and "enter" for text; do not say "type in". |
| Guideline |  |  | Capitalize key names and join key combinations with a plus sign. | Warning |  | Press ctrl+s to save. | Press Ctrl+S to save. | Write key names with an initial capital and join combinations with a plus sign, as in Ctrl+S. |
| Guideline |  |  | Format interface elements in bold and file names, commands, and values in code font. | Warning |  | Select Save and run deploy.sh. | Select **Save** and run `deploy.sh`. | Interface elements are bold. File names, commands and values are in code font. |
| Guideline |  |  | Limit procedures to seven steps. | Warning |  | The procedure has eight steps. | The procedure has seven steps. | A procedure has no more than seven steps. |
| Guideline |  |  | Put a condition before its instruction. | Warning |  | Skip this step if you use SSO. | If you use SSO, skip this step. | Put the condition before the instruction: "If you use SSO, skip this step". |
| Guideline |  |  | Say sign in and sign out; avoid these terms in other contexts only if the meaning differs. | Error |  | Log into the console to manage projects. | Sign in to the console to manage projects. | Say "sign in" and "sign out", never "log in", "log into" or "logout". |
| Guideline |  |  | Use sentence case in headings. | Warning |  | The heading is "Restart The Service". | The heading is "Restart the service". | Use sentence case in headings. |
| Guideline |  |  | Omit end punctuation from headings. | Warning |  | The heading is "Restart the service!". | The heading is "Restart the service". | Headings have no end punctuation. |
| Guideline |  |  | Introduce each list with a full sentence. | Warning |  | Requirements: | The following requirements apply: | Introduce a list with a full sentence. |
| Guideline |  |  | Use the serial comma in a list of three or more items. | Warning |  | The service manages users, projects and deployments. | The service manages users, projects, and deployments. | Use the serial comma. |
| Pattern | \d(?:KB\|MB\|GB\|ms)\b |  |  | Warning |  | Set the limit to 4GB. | Set the limit to 4 GB. | Put a space between a number and its unit: 4 GB, 200 ms. |
| Guideline |  |  | Write GB, not Gb, when you mean gigabytes. | Error |  | The file is 4 Gb. | The file is 4 GB. | Use the binary-free forms KB, MB and GB; never write "Gb" when you mean gigabytes. |
| Pattern | \d{1,2}/\d{1,2}/\d{2,4} | Use an ISO date |  | Warning |  | The deployment date is 3/4/26. | The deployment date is 2026-03-04. | Dates are written in ISO form, 2026-03-04, never 3/4/26. |
| Guideline |  |  | Give times in UTC using the 24-hour clock, without am or pm. | Warning |  | The deployment starts at 3:30 pm. | The deployment starts at 15:30 UTC. | Give times in UTC with the 24-hour clock and no "am" or "pm". |
| Pattern | \b\d{4,}\b |  |  | Warning |  | The total is 10000. | The total is 10,000. | Write thousands with a comma: 10,000. |
| Pattern | \s+% |  |  | Warning |  | The rate is 5 %. | The rate is 5%. | Do not use the % sign without a number, and do not leave a space before it. |
| Pattern | (?<!\d)% |  |  | Warning |  | The rate is %. | The rate is 5%. | Do not use the % sign without a number, and do not leave a space before it. |
| Pattern | ! |  |  | Warning |  | The service is ready! | The service is ready. | No exclamation marks. |
| Pattern | \.\s{2,} |  |  | Warning |  | The service is ready.  Restart it now. | The service is ready. Restart it now. | One space after a full stop. |
| Guideline |  |  | Avoid ampersands in running text. | Warning |  | The service handles users & projects. | The service handles users and projects. | Do not use ampersands in running text. |
| Guideline |  |  | Replace semicolons with two sentences. | Suggestion |  | The service starts; the database connects. | The service starts. The database connects. | Avoid semicolons; write two sentences. |
| Pattern | \be\.g\. | for example |  | Warning |  | Add a value, e.g. a region name. | Add a value, for example a region name. | Write "for example" and "that is" in place of "e.g." and "i.e.". |
| Pattern | \bi\.e\. | that is |  | Warning |  | The setting is optional, i.e. you can omit it. | The setting is optional, that is, you can omit it. | Write "for example" and "that is" in place of "e.g." and "i.e.". |
| Guideline |  |  | Begin each release-note entry with a past-tense verb. | Warning |  | The setting now supports custom domains. | Added support for custom domains. | In release notes, begin each entry with a past-tense verb. |
| Guideline |  |  | Use we only in release notes; elsewhere, make the product or reader the subject. | Warning |  | We encrypt your data at rest. | The service encrypts your data at rest. | In release notes only, you may write "we"; elsewhere the product or the reader is the subject. |
| Guideline |  |  | Never describe a fix as minor. | Error |  | This release includes a minor fix for login errors. | This release fixes login errors. | Never describe a fix as "minor". |
| Guideline |  |  | Test every procedure on a clean account before publishing it. | Warning |  | The procedure has not been tested on a clean account. | The procedure was tested on a clean account. | Test every one on a clean account before you publish it. |
```