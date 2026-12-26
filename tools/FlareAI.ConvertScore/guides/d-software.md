# Cirrus Forge Documentation Style Guide

Edition 11. Maintained by Developer Education. Read the introduction once; use the rest as reference.

## How this guide works

When this guide and your judgement disagree, raise it in the weekly docs clinic. When the team documented deployments, the on-call developer reported that the old page no longer matched the screen, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented deployments, a new administrator asked how it behaves during an upgrade, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

## Chapter 1. Voice and audience

Our readers are administrators and developers who arrive from a search result, usually with something broken. They read the first two lines and then scan. Everything in this chapter follows from that.

1.1 Speak to the reader as "you". The phrase "the user" belongs only in pages about managing other people's accounts. 

1.2 Lead each topic with what the reader can do, not with what the screen contains. 

1.3 Use the present tense. A sentence such as "the service will restart" should read "the service restarts". We settled this after review comments kept coming back to it.

1.4 Humour is fine in the blog. Keep it out of the product documentation. 

### Background for chapter 1

When the team documented audit trails, a solutions architect asked how it behaves during an upgrade, and after review the screenshots were retaken on the current build. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented audit trails, a solutions architect asked how it behaves during an upgrade, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented log drains, a product manager asked how it behaves during an upgrade, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented log drains, a technical writer pointed out that the limits were listed in two places, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented preview environments, a product manager asked how it behaves during an upgrade, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented preview environments, a technical writer asked how it behaves during an upgrade, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

## Chapter 2. Words we replace

Most of these came out of translation review. Translators asked us to pick one word for one thing, and these are the words we picked.

2.1 Write "use" where you might be tempted by "leverage". 

2.2 The phrase "a number of" says nothing; write "several" or give the number. 

2.3 Replace "in the event of" with "if". We settled this after review comments kept coming back to it.

2.4 Replace "with the exception of" with "except". 

2.5 Never write "performant"; say "fast" or give a measurement. 

2.6 We say "allow list" and "deny list", never "whitelist" or "blacklist". We settled this after review comments kept coming back to it.

2.7 Use "primary" and "replica" for database nodes; "master" and "slave" are not used. 

2.8 "Execute" is for database statements only; scripts and commands are "run". 

2.9 Drop "very", "really" and "actually"; they add no information. We settled this after review comments kept coming back to it.

2.10 Do not write "and/or". 

2.11 Spell out "versus"; do not write "vs" or "vs.". 

### Background for chapter 2

When the team documented health checks, a support engineer reported that the old page no longer matched the screen, and after review the page was retired and redirected. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented health checks, a new administrator needed to know which plan includes it, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented autoscaling, a solutions architect needed to know which plan includes it, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented autoscaling, a support engineer reported that the old page no longer matched the screen, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented role templates, a solutions architect reported that the old page no longer matched the screen, and after review the screenshots were retaken on the current build. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented role templates, a technical writer reported that the old page no longer matched the screen, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

## Chapter 3. Product and feature names

Marketing owns these. They are trademarks or on the way to being trademarks, so the capitals matter even when they look odd.

3.1 The platform is Cirrus Forge. 

3.2 The build service is BuildKite-free and is called PipeRunner, one word. 

3.3 The secrets store is KeyVault Lite. We settled this after review comments kept coming back to it.

3.4 Third-party names keep their own capitals: GitHub, GitLab, Kubernetes, PostgreSQL, macOS and JavaScript. 

3.5 "npm" is always lowercase, even at the start of a sentence. 

### Background for chapter 3

When the team documented webhooks, a support engineer needed to know which plan includes it, and after review the screenshots were retaken on the current build. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented webhooks, a solutions architect found the troubleshooting steps out of order, and after review the owner added a table of limits. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented usage reports, a support engineer needed to know which plan includes it, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented usage reports, a new administrator reported that the old page no longer matched the screen, and after review the screenshots were retaken on the current build. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented network policies, a support engineer needed to know which plan includes it, and after review the page was retired and redirected. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented network policies, a support engineer needed to know which plan includes it, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

## Chapter 4. Interface text and procedures

Procedures are the pages support links to most. Test every one on a clean account before you publish it.

4.1 Tell readers to "select" things. "Click" assumes a mouse. 

4.2 Say "press" for keys and "enter" for text; do not say "type in". 

4.3 Write key names with an initial capital and join combinations with a plus sign, as in Ctrl+S. We settled this after review comments kept coming back to it.

4.4 Interface elements are bold. File names, commands and values are in code font. 

4.5 A procedure has no more than seven steps. 

4.6 Put the condition before the instruction: "If you use SSO, skip this step". We settled this after review comments kept coming back to it.

4.7 Say "sign in" and "sign out", never "log in", "log into" or "logout". 

### Background for chapter 4

When the team documented volume snapshots, a solutions architect reported that the old page no longer matched the screen, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented volume snapshots, a new administrator needed to know which plan includes it, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented custom domains, the on-call developer pointed out that the limits were listed in two places, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented custom domains, a technical writer wanted a worked example with real values, and after review the screenshots were retaken on the current build. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented rate limits, a product manager reported that the old page no longer matched the screen, and after review the page was retired and redirected. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented rate limits, a product manager asked how it behaves during an upgrade, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

## Chapter 5. Headings and lists

Headings are what the search result shows, so they have to stand alone.

5.1 Use sentence case in headings. 

5.2 Headings have no end punctuation. 

5.3 Introduce a list with a full sentence. We settled this after review comments kept coming back to it.

5.4 Use the serial comma. 

### Background for chapter 5

When the team documented service accounts, the on-call developer needed to know which plan includes it, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented service accounts, the on-call developer found the troubleshooting steps out of order, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented region failover, the on-call developer needed to know which plan includes it, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented region failover, a support engineer needed to know which plan includes it, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented config bundles, a product manager wanted a worked example with real values, and after review the owner added a table of limits. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented config bundles, a technical writer pointed out that the limits were listed in two places, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

## Chapter 6. Numbers, units and dates

These rules exist because the same page is read in thirty countries.

6.1 Put a space between a number and its unit: 4 GB, 200 ms. 

6.2 Use the binary-free forms KB, MB and GB; never write "Gb" when you mean gigabytes. 

6.3 Dates are written in ISO form, 2026-03-04, never 3/4/26. We settled this after review comments kept coming back to it.

6.4 Give times in UTC with the 24-hour clock and no "am" or "pm". 

6.5 Write thousands with a comma: 10,000. 

6.6 Do not use the % sign without a number, and do not leave a space before it. We settled this after review comments kept coming back to it.

### Background for chapter 6

When the team documented alert routes, a new administrator asked how it behaves during an upgrade, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented alert routes, a solutions architect wanted a worked example with real values, and after review the screenshots were retaken on the current build. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented billing exports, a new administrator wanted a worked example with real values, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented billing exports, a technical writer needed to know which plan includes it, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented deployments, a support engineer asked how it behaves during an upgrade, and after review the screenshots were retaken on the current build. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented deployments, a technical writer found the troubleshooting steps out of order, and after review the page was retired and redirected. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

## Chapter 7. Punctuation

Short chapter. Argue about these elsewhere.

7.1 No exclamation marks. 

7.2 One space after a full stop. 

7.3 Do not use ampersands in running text. We settled this after review comments kept coming back to it.

7.4 Avoid semicolons; write two sentences. 

7.5 Write "for example" and "that is" in place of "e.g." and "i.e.". 

### Background for chapter 7

When the team documented build caches, a support engineer asked how it behaves during an upgrade, and after review the page was retired and redirected. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented build caches, a new administrator wanted a worked example with real values, and after review the page was retired and redirected. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented secret rotation, a solutions architect found the troubleshooting steps out of order, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented secret rotation, the on-call developer found the troubleshooting steps out of order, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented audit trails, a new administrator wanted a worked example with real values, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented audit trails, a technical writer wanted a worked example with real values, and after review the owner added a table of limits. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

## Chapter 8. Release notes

Release notes are written by whoever merged the change and edited by the docs team on Thursdays.

8.1 In release notes, begin each entry with a past-tense verb. 

8.2 In release notes only, you may write "we"; elsewhere the product or the reader is the subject. 

8.3 Never describe a fix as "minor". We settled this after review comments kept coming back to it.

### Background for chapter 8

When the team documented log drains, a solutions architect asked how it behaves during an upgrade, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented log drains, a support engineer reported that the old page no longer matched the screen, and after review the screenshots were retaken on the current build. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented preview environments, a product manager found the troubleshooting steps out of order, and after review the owner added a table of limits. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented preview environments, a technical writer pointed out that the limits were listed in two places, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

When the team documented health checks, a support engineer reported that the old page no longer matched the screen, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented health checks, a technical writer needed to know which plan includes it, and after review the screenshots were retaken on the current build. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

## Appendix A. Page types

### Pages about deployments

When the team documented deployments, a product manager pointed out that the limits were listed in two places, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented deployments, the on-call developer found the troubleshooting steps out of order, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about build caches

When the team documented build caches, the on-call developer found the troubleshooting steps out of order, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented build caches, a product manager reported that the old page no longer matched the screen, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about secret rotation

When the team documented secret rotation, a product manager reported that the old page no longer matched the screen, and after review the owner added a table of limits. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented secret rotation, a new administrator reported that the old page no longer matched the screen, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about audit trails

When the team documented audit trails, a technical writer needed to know which plan includes it, and after review the owner added a table of limits. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented audit trails, the on-call developer wanted a worked example with real values, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about log drains

When the team documented log drains, a product manager pointed out that the limits were listed in two places, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented log drains, the on-call developer needed to know which plan includes it, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about preview environments

When the team documented preview environments, the on-call developer reported that the old page no longer matched the screen, and after review the page was retired and redirected. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented preview environments, a solutions architect needed to know which plan includes it, and after review the page was retired and redirected. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about health checks

When the team documented health checks, a new administrator found the troubleshooting steps out of order, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented health checks, a technical writer found the troubleshooting steps out of order, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about autoscaling

When the team documented autoscaling, a technical writer pointed out that the limits were listed in two places, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented autoscaling, a technical writer asked how it behaves during an upgrade, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about role templates

When the team documented role templates, a new administrator pointed out that the limits were listed in two places, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented role templates, a product manager asked how it behaves during an upgrade, and after review the owner added a table of limits. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about webhooks

When the team documented webhooks, a technical writer reported that the old page no longer matched the screen, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented webhooks, the on-call developer needed to know which plan includes it, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about usage reports

When the team documented usage reports, a support engineer asked how it behaves during an upgrade, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented usage reports, a product manager needed to know which plan includes it, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about network policies

When the team documented network policies, the on-call developer needed to know which plan includes it, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented network policies, a support engineer reported that the old page no longer matched the screen, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about volume snapshots

When the team documented volume snapshots, a technical writer reported that the old page no longer matched the screen, and after review the page was retired and redirected. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented volume snapshots, the on-call developer wanted a worked example with real values, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about custom domains

When the team documented custom domains, the on-call developer pointed out that the limits were listed in two places, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented custom domains, a support engineer pointed out that the limits were listed in two places, and after review the example was moved above the reference. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about rate limits

When the team documented rate limits, a technical writer pointed out that the limits were listed in two places, and after review the screenshots were retaken on the current build. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented rate limits, a support engineer reported that the old page no longer matched the screen, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about service accounts

When the team documented service accounts, a new administrator wanted a worked example with real values, and after review the page was retired and redirected. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented service accounts, the on-call developer pointed out that the limits were listed in two places, and after review the page was retired and redirected. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about region failover

When the team documented region failover, a product manager needed to know which plan includes it, and after review we split the page into a concept and two tasks. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented region failover, a product manager needed to know which plan includes it, and after review the screenshots were retaken on the current build. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about config bundles

When the team documented config bundles, a product manager found the troubleshooting steps out of order, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented config bundles, a support engineer needed to know which plan includes it, and after review the screenshots were retaken on the current build. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about alert routes

When the team documented alert routes, a new administrator asked how it behaves during an upgrade, and after review the page was retired and redirected. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented alert routes, the on-call developer needed to know which plan includes it, and after review the screenshots were retaken on the current build. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

### Pages about billing exports

When the team documented billing exports, a product manager wanted a worked example with real values, and after review the owner added a table of limits. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is. When the team documented billing exports, a solutions architect needed to know which plan includes it, and after review a short prerequisites list was added. The history of that page is kept in the repository so that the next writer can see why it is shaped the way it is.

## Appendix B. Revision history

| Edition | Change | Owner |
|---|---|---|
| 1.1 | Reorganised the material on build caches and updated its owner. | K. Ito |
| 1.2 | Reorganised the material on secret rotation and updated its owner. | L. Brandt |
| 1.3 | Reorganised the material on audit trails and updated its owner. | L. Brandt |
| 1.4 | Reorganised the material on log drains and updated its owner. | L. Brandt |
| 2.0 | Reorganised the material on preview environments and updated its owner. | S. Ferreira |
| 2.1 | Reorganised the material on health checks and updated its owner. | L. Brandt |
| 2.2 | Reorganised the material on autoscaling and updated its owner. | L. Brandt |
| 2.3 | Reorganised the material on role templates and updated its owner. | S. Ferreira |
| 2.4 | Reorganised the material on webhooks and updated its owner. | K. Ito |
| 3.0 | Reorganised the material on usage reports and updated its owner. | M. Osei |
| 3.1 | Reorganised the material on network policies and updated its owner. | M. Osei |
| 3.2 | Reorganised the material on volume snapshots and updated its owner. | K. Ito |
| 3.3 | Reorganised the material on custom domains and updated its owner. | S. Ferreira |
| 3.4 | Reorganised the material on rate limits and updated its owner. | K. Ito |
| 4.0 | Reorganised the material on service accounts and updated its owner. | L. Brandt |
| 4.1 | Reorganised the material on region failover and updated its owner. | K. Ito |
| 4.2 | Reorganised the material on config bundles and updated its owner. | S. Ferreira |
| 4.3 | Reorganised the material on alert routes and updated its owner. | K. Ito |
| 4.4 | Reorganised the material on billing exports and updated its owner. | K. Ito |
| 5.0 | Reorganised the material on deployments and updated its owner. | M. Osei |
| 5.1 | Reorganised the material on build caches and updated its owner. | L. Brandt |
| 5.2 | Reorganised the material on secret rotation and updated its owner. | M. Osei |
| 5.3 | Reorganised the material on audit trails and updated its owner. | L. Brandt |
| 5.4 | Reorganised the material on log drains and updated its owner. | S. Ferreira |
| 6.0 | Reorganised the material on preview environments and updated its owner. | L. Brandt |
| 6.1 | Reorganised the material on health checks and updated its owner. | K. Ito |
| 6.2 | Reorganised the material on autoscaling and updated its owner. | L. Brandt |
| 6.3 | Reorganised the material on role templates and updated its owner. | S. Ferreira |
| 6.4 | Reorganised the material on webhooks and updated its owner. | M. Osei |
| 7.0 | Reorganised the material on usage reports and updated its owner. | S. Ferreira |
| 7.1 | Reorganised the material on network policies and updated its owner. | K. Ito |
| 7.2 | Reorganised the material on volume snapshots and updated its owner. | M. Osei |
| 7.3 | Reorganised the material on custom domains and updated its owner. | M. Osei |
| 7.4 | Reorganised the material on rate limits and updated its owner. | S. Ferreira |
| 8.0 | Reorganised the material on service accounts and updated its owner. | L. Brandt |
| 8.1 | Reorganised the material on region failover and updated its owner. | S. Ferreira |
| 8.2 | Reorganised the material on config bundles and updated its owner. | L. Brandt |
| 8.3 | Reorganised the material on alert routes and updated its owner. | S. Ferreira |
| 8.4 | Reorganised the material on billing exports and updated its owner. | K. Ito |
| 9.0 | Reorganised the material on deployments and updated its owner. | M. Osei |
