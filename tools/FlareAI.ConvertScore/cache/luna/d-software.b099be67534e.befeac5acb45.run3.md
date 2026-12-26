```markdown
| Type | Don't write | Write instead | Guideline | Level | Reason | Bad example | Good example | Source sentence |
|---|---|---|---|---|---|---|---|---|
| Guideline |  |  | Address the reader as you. | Warning |  | The administrator can restart the service. | You can restart the service. | 1.1 Speak to the reader as "you". |
| Guideline |  |  | Use the phrase the user only when writing about managing other people's accounts. | Warning |  | The user can restart the service. | You can restart the service. | The phrase "the user" belongs only in pages about managing other people's accounts. |
| Guideline |  |  | Lead each topic with what the reader can do. | Warning |  | The dashboard contains a restart button. | You can restart the service from the dashboard. | 1.2 Lead each topic with what the reader can do, not with what the screen contains. |
| Guideline |  |  | Write in the present tense. | Warning |  | The service will restart after the update. | The service restarts after the update. | 1.3 Use the present tense. |
| Guideline |  |  | Keep humour out of product documentation. | Warning |  | The server takes a coffee break during updates. | The server pauses during updates. | 1.4 Humour is fine in the blog. |
| Word | leverage | use |  | Warning |  | Leverage the dashboard to review alerts. | Use the dashboard to review alerts. | 2.1 Write "use" where you might be tempted by "leverage". |
| Word | a number of | several |  | Warning |  | A number of services are available. | Several services are available. | 2.2 The phrase "a number of" says nothing; write "several" or give the number. |
| Word | in the event of | if |  | Warning |  | In the event of an error, restart the service. | If an error occurs, restart the service. | 2.3 Replace "in the event of" with "if". |
| Word | with the exception of | except |  | Warning |  | All services, with the exception of the proxy, restart. | All services except the proxy restart. | 2.4 Replace "with the exception of" with "except". |
| Word | performant | fast |  | Error |  | The new service is performant. | The new service is fast. | 2.5 Never write "performant"; say "fast" or give a measurement. |
| Word | whitelist | allow list |  | Error |  | Add the address to the whitelist. | Add the address to the allow list. | 2.6 We say "allow list" and "deny list", never "whitelist" or "blacklist". |
| Word | blacklist | deny list |  | Error |  | Add the address to the blacklist. | Add the address to the deny list. | 2.6 We say "allow list" and "deny list", never "whitelist" or "blacklist". |
| Guideline |  |  | Use primary and replica for database nodes instead of master and slave. | Warning |  | The master node replicates data to the slave node. | The primary node replicates data to the replica node. | 2.7 Use "primary" and "replica" for database nodes; "master" and "slave" are not used. |
| Guideline |  |  | Use execute only for database statements, and use run for scripts and commands. | Warning |  | Execute the deployment script. | Run the deployment script. | 2.8 "Execute" is for database statements only; scripts and commands are "run". |
| Word | very | (delete) |  | Warning | They add no information. | The service is very fast. | The service is fast. | 2.9 Drop "very", "really" and "actually"; they add no information. |
| Word | really | (delete) |  | Warning | They add no information. | The service is really fast. | The service is fast. | 2.9 Drop "very", "really" and "actually"; they add no information. |
| Word | actually | (delete) |  | Warning | They add no information. | The service is actually fast. | The service is fast. | 2.9 Drop "very", "really" and "actually"; they add no information. |
| Word | and/or | or |  | Error |  | Select email and/or SMS notifications. | Select email or SMS notifications. | 2.10 Do not write "and/or". |
| Pattern | \bvs\.? | versus |  | Warning |  | Compare the basic plan vs. the premium plan. | Compare the basic plan versus the premium plan. | 2.11 Spell out "versus"; do not write "vs" or "vs.". |
| Term | Cirrus forge, CirrusForge | Cirrus Forge |  | Warning |  | Cirrus forge provides the platform. | Cirrus Forge provides the platform. | 3.1 The platform is Cirrus Forge. |
| Term | Buildkite-free, BuildKite Free | BuildKite-free |  | Warning |  | The build service is Buildkite-free. | The build service is BuildKite-free. | 3.2 The build service is BuildKite-free and is called PipeRunner, one word. |
| Term | Piperunner, Pipe Runner | PipeRunner |  | Warning |  | The build service is called Pipe Runner. | The build service is called PipeRunner. | 3.2 The build service is BuildKite-free and is called PipeRunner, one word. |
| Term | Keyvault Lite, KeyVaultLite | KeyVault Lite |  | Warning |  | Store secrets in Keyvault Lite. | Store secrets in KeyVault Lite. | 3.3 The secrets store is KeyVault Lite. |
| Term | Github | GitHub |  | Warning |  | Connect your Github account. | Connect your GitHub account. | 3.4 Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Gitlab | GitLab |  | Warning |  | Connect your Gitlab account. | Connect your GitLab account. | 3.4 Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Kubernetes (lowercase variant: kubernetes) | Kubernetes |  | Warning |  | Deploy the app on kubernetes. | Deploy the app on Kubernetes. | 3.4 Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Postgresql | PostgreSQL |  | Warning |  | Store the data in Postgresql. | Store the data in PostgreSQL. | 3.4 Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | MacOS | macOS |  | Warning |  | The client runs on MacOS. | The client runs on macOS. | 3.4 Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | Javascript | JavaScript |  | Warning |  | The page uses Javascript. | The page uses JavaScript. | 3.4 Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. |
| Term | NPM | npm |  | Warning |  | Install the package with NPM. | Install the package with npm. | 3.5 "npm" is always lowercase, even at the start of a sentence. |
| Guideline |  |  | Keep npm lowercase even at the start of a sentence. | Warning |  | Npm installs the package. | npm installs the package. | 3.5 "npm" is always lowercase, even at the start of a sentence. |
| Word | Click | select |  | Warning | Click assumes a mouse. | Click the Save button. | Select the Save button. | 4.1 Tell readers to "select" things. |
| Word | click | select |  | Warning | Click assumes a mouse. | Click the Save button. | Select the Save button. | 4.1 Tell readers to "select" things. |
| Word | type in | enter |  | Error |  | Type in your account name. | Enter your account name. | 4.2 Say "press" for keys and "enter" for text; do not say "type in". |
| Guideline |  |  | Say press for keys and enter for text. | Warning |  | Type the letter S to save the file. | Press S to save the file. | 4.2 Say "press" for keys and "enter" for text; do not say "type in". |
| Guideline |  |  | Capitalize key names and join key combinations with a plus sign. | Warning |  | Press ctrl+s to save the file. | Press Ctrl+S to save the file. | 4.3 Write key names with an initial capital and join combinations with a plus sign, as in Ctrl+S. |
| Guideline |  |  | Bold interface elements. | Warning |  | Select Save. | Select **Save**. | 4.4 Interface elements are bold. |
| Guideline |  |  | Set file names, commands, and values in code font. | Warning |  | Run deploy.sh. | Run `deploy.sh`. | File names, commands and values are in code font. |
| Guideline |  |  | Limit procedures to seven steps. | Warning |  | Follow these eight steps to configure the service. | Follow these seven steps to configure the service. | 4.5 A procedure has no more than seven steps. |
| Guideline |  |  | Put a condition before the instruction. | Warning |  | Skip this step if you use SSO. | If you use SSO, skip this step. | 4.6 Put the condition before the instruction: "If you use SSO, skip this step". |
| Word | log in | sign in |  | Error |  | Log in to the dashboard. | Sign in to the dashboard. | 4.7 Say "sign in" and "sign out", never "log in", "log into" or "logout". |
| Word | log into | sign in to |  | Error |  | Log into the dashboard. | Sign in to the dashboard. | 4.7 Say "sign in" and "sign out", never "log in", "log into" or "logout". |
| Word | logout | sign out |  | Error |  | Select logout to end your session. | Select sign out to end your session. | 4.7 Say "sign in" and "sign out", never "log in", "log into" or "logout". |
| Guideline |  |  | Use sentence case in headings. | Warning |  | Configure Your Account | Configure your account | 5.1 Use sentence case in headings. |
| Guideline |  |  | Remove end punctuation from headings. | Warning |  | Configure your account. | Configure your account | 5.2 Headings have no end punctuation. |
| Guideline |  |  | Introduce each list with a full sentence. | Warning |  | Requirements: | The service requires the following items: | 5.3 Introduce a list with a full sentence. |
| Guideline |  |  | Use the serial comma in a list of three or more items. | Warning |  | The service supports email, SMS and voice alerts. | The service supports email, SMS, and voice alerts. | 5.4 Use the serial comma. |
| Pattern | \d(?=[A-Za-z]) |  |  | Warning |  | Set the limit to 4GB. | Set the limit to 4 GB. | 6.1 Put a space between a number and its unit: 4 GB, 200 ms. |
| Term | Gb | GB |  | Error |  | The archive is 4 Gb. | The archive is 4 GB. | 6.2 Use the binary-free forms KB, MB and GB; never write "Gb" when you mean gigabytes. |
| Pattern | \b\d{1,2}/\d{1,2}/\d{2,4}\b |  |  | Warning |  | The maintenance date is 3/4/26. | The maintenance date is 2026-03-04. | 6.3 Dates are written in ISO form, 2026-03-04, never 3/4/26. |
| Guideline |  |  | Give times in UTC using the 24-hour clock. | Warning |  | The service restarts at 3:00 pm. | The service restarts at 15:00 UTC. | 6.4 Give times in UTC with the 24-hour clock and no "am" or "pm". |
| Pattern | \b\d{1,3}(?:\d{3})+\b |  |  | Warning |  | The export contains 10000 records. | The export contains 10,000 records. | 6.5 Write thousands with a comma: 10,000. |
| Pattern | (?<!\d)% | (delete) |  | Error |  | The maximum is %. | The maximum is not specified. | 6.6 Do not use the % sign without a number, and do not leave a space before it. |
| Pattern | \d\s+% |  |  | Error |  | The service uses 25 % of the quota. | The service uses 25% of the quota. | 6.6 Do not use the % sign without a number, and do not leave a space before it. |
| Pattern | ! | (delete) |  | Warning |  | The service is ready! | The service is ready. | 7.1 No exclamation marks. |
| Pattern | \.\s{2,} | \. |  | Warning |  | Restart the service.  Then check its status. | Restart the service. Then check its status. | 7.2 One space after a full stop. |
| Guideline |  |  | Do not use ampersands in running text. | Error |  | Configure alerts & notifications. | Configure alerts and notifications. | 7.3 Do not use ampersands in running text. |
| Guideline |  |  | Avoid semicolons by writing two sentences. | Warning |  | The service is ready; start the deployment. | The service is ready. Start the deployment. | 7.4 Avoid semicolons; write two sentences. |
| Pattern | \be\.g\. | for example |  | Warning |  | Enable a notification, e.g., an email alert. | Enable a notification, for example, an email alert. | 7.5 Write "for example" and "that is" in place of "e.g." and "i.e.". |
| Pattern | \bi\.e\. | that is |  | Warning |  | The cache is local, i.e., stored on this host. | The cache is local, that is, stored on this host. | 7.5 Write "for example" and "that is" in place of "e.g." and "i.e.". |
| Guideline |  |  | Begin each release-note entry with a past-tense verb. | Warning |  | Adds support for scheduled exports. | Added support for scheduled exports. | 8.1 In release notes, begin each entry with a past-tense verb. |
| Guideline |  |  | Use we only in release notes; elsewhere make the product or reader the subject. | Warning |  | We send an alert when the service stops. | The service sends an alert when it stops. | 8.2 In release notes only, you may write "we"; elsewhere the product or the reader is the subject. |
| Guideline |  |  | Never describe a fix as minor. | Error |  | This release includes a minor fix for exports. | This release fixes an issue with exports. | 8.3 Never describe a fix as "minor". |
```