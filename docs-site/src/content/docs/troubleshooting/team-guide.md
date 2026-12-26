---
title: Fix team style guide problems
description: The team guide can't be read or has changed, or your rule or request wasn't sent.
sidebar:
  order: 5
---

## Is my team guide in use?

Look at **Settings > Style guide**, or at the line about your team guide in the issues pane. It names the guide and says how many rules it has, or says why it isn't used.

## "Your team's style guide couldn't be read"

House Style can't reach the team's guide folder, such as when you're offline. It lints with the copy it saved the last time it could reach the folder, and says the date of that copy after each lint. If it has no copy yet, it lints with Google's guide, the starter rules and your own changes. You can't change the team's rules until the folder is back.

Check the folder in **Settings > Style guide**, and that your network, VPN or synced drive is connected. If the message says you can't read it, ask whoever manages the folder for read access.

## "Your team's style guide has no rules yet"

The folder you chose is a Flare project with nothing House Style can read in `Content\Resources\StyleGuide`. House Style lints with Google's guide until you add rules. See [Maintain the style guide](/docs/team-style-guide/maintain-the-style-guide/).

## "Isn't a Flare project"

Choose the folder that holds the guide's `.flprj` file.

## "The team style guide ... has changed"

A newer version is on your team's Git server. Pull it to get the latest rules, and then lint again.

::next-release[House Style tells you when your team guide in Git has changed.]{version="0.3.23"}

## "Couldn't check ... for updates"

The message ends with the reason. This check is for a guide kept in Git.

| Reason | What to do |
|---|---|
| **you aren't signed in to Git** | Pull the guide once and sign in. |
| **Git isn't installed on this computer** | Install Git. |
| **the Git server couldn't be reached** or **took too long to answer** | Check your network or VPN. |
| **the server didn't find it, or you don't have access** | Ask your style guide owner for access to the repository. |
| **its branch is no longer on the server** or **isn't linked to a branch on a server** | Switch your clone to the team's branch. |
| **the clone isn't on a branch** | Check out the team's branch. |
| **its Git address doesn't start with https**, **contains a password** or **isn't one House Style can use** | Clone the guide again from an `https` address without a password in it. |
| **the folder is a linked Git checkout** | Use an ordinary clone. |
| **couldn't read its Git files** or **Git reported an error** | Pull the guide yourself to see Git's message. |

## "Your rule is kept and sent later"

House Style couldn't write to the team feedback folder. It sends your rule the next time you lint. If it keeps happening, check the folder in **Settings > Style guide**, or ask your style guide owner for access.

## "Saved but not sent yet"

The same applies to a request. House Style keeps it and sends it the next time you lint. **My Requests** shows it as not sent yet until then.
