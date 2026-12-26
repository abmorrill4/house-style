---
title: Set up a team style guide
description: Create or share the team's guide, choose who can change it, set up the feedback folder, and decide requests.
sidebar:
  order: 3
---

This topic is for style guide owners. A team shares one style guide, a Flare project in a shared folder. When the guide has owners, they change it and other writers send requests.

## Create the guide

You can start from nothing, or from the rules and changes you already use.

### Start an empty guide

1. Select **House Style**, open the menu under **Style Guide Settings**, and then select **New Style Guide**. You can also find it in setup and in **Settings > Style guide**.
2. Enter a name for the guide.
3. Choose an empty folder that every writer can open, such as one on OneDrive, SharePoint, Google Drive or a network drive.
4. Select **Create**. House Style uses the new guide.

A new guide has no rules or glossary terms of its own. Google's rules apply too unless you turn them off.

### Share your own guide

1. Open the menu under **Style Guide Settings**, and then select **Share with My Team**.
2. Enter a name and choose an empty folder that every writer can open.
3. Select **Share**.

Your rules, your changes and the rules that come with House Style go into the new guide, and the owners can change them like any other team rule. In a project with its own rules, those rules now come before the ones you shared. House Style then uses the shared guide, and keeps a backup of your own.

If you already use a team guide, remove its folder in **Settings > Style guide** first.

## Choose how the guide works

Select **House Style > Style Guide Settings**.

- **Name** is how the guide appears in the issues pane, in **Rules** and in messages.
- **Use Google's rules too** turns Google's rules on or off for everyone on the team. When they're off, the issues pane says so.
- **Who can change this guide** is **Anyone on the team** or **Owners approve changes**. With owners, list one email address or Windows user name on each line, and include yourself. Other writers send their changes to the owners as requests.

Anyone can open the window. Only the owners can save it when the guide has owners.

The owners get **Rule Decisions**, **Import Rules** and **Test Rules** on the ribbon. When the guide has no owners, everyone on the team gets them. The ribbon changes the next time you start Flare.

## Give the team access

1. Set the folder's permissions. Owners can edit, and everyone else can only read. If anyone on the team can change the guide, everyone needs to edit.
2. Create a second shared folder for team feedback. Every writer can edit it. Requests and review decisions go there.
3. Tell the writers both folder paths. Each writer chooses the guide folder in setup or in **Settings > Style guide**, and the feedback folder in setup or in **Settings > Style guide > Team feedback folder**.

Each writer's own changes still apply to their topics on top of the team's guide.

To change one of House Style's default changes to Google's rules, add a row for the same rule to your guide's Rule/Setting table. Your row wins.

## Decide requests

Select **House Style > Rule Decisions**. Open requests are listed under **Requests to the style guide owners**, with the writer's reason and example text.

![The Rule Decisions window with one open request to add a rule, and the request's details below the list.](../../../assets/screenshots/rule-decisions.png)

- Select **Approve or decline…**. You can adjust the change before you approve it, and add a note.
- An approved change is written to the guide. Writers get it on their next lint.
- An approved project exception is written into that writer's project by their copy of House Style.
- The writer sees your decision and note on their next lint, and in **My Requests**.

Owners change rules directly, from the issues pane or **Rules**. To see every rule that is disabled or changed, with who, when and why, select **Disabled Rules…** in Rule Decisions.

## Files in the guide's FlareAI folder

| File | What it does |
|---|---|
| `owners.txt` | The owners, as listed in **Style Guide Settings**. If the file exists but a writer can't read it, every change from that writer goes to the owners as a request. |
| `guide.txt` | The guide's name and whether Google's rules are used, as set in **Style Guide Settings**. |
| `layer.txt` | A fixed name for the guide's rules, so rule references match on every computer. |
| `attribution.txt` (copy `attribution.example.txt`) | `attribution = counts` (the default) or `attribution = names`. See below. |
| `models.json` | The AI models every writer uses. See [Models and cost](/docs/settings-and-privacy/models-and-cost/). |
| `prompts/*.md` | Your team's versions of the AI's instructions. Create them with **Customize AI prompts…** in Rule Decisions. |

Changes to `owners.txt` and to folder permissions apply at the next rule change, without restarting Flare.

## What the team feedback folder holds

Each writer's decisions on issues (change, ignore, edit) and requests: the rule, the words it flagged, the reason if one was given, and the topic's filename. Who made each one depends on `attribution.txt`:

- `counts`: no names. Each computer has a random ID, so owners see "3 writers", not who.
- `names`: each writer's email address is recorded, and Rule Decisions shows it.

Without a team feedback folder, decisions stay on each writer's computer, and writers can't send requests.

## Keep the guide in source control instead

If your team uses Git, keep the guide in a repository. Give each writer their own clone, and have them choose it in Settings, instead of several people working in one shared Git folder. That keeps everyone's copy independent. Protect the main branch so only owners can merge.

House Style checks the server for a newer version of the guide when Flare starts, when you change **Settings** and when you lint. When the guide has changed, the pane says so after you lint. Pull to get the latest rules.

The check needs Git on your computer and a clone whose address starts with `https`. For a private repository it uses the sign-in Git has already saved, and it never opens a sign-in window. The check doesn't use Windows sign-in, so it can't check a server that accepts only Windows sign-in. When it can't check, the line about your team guide in the pane says why. For example, it says **you aren't signed in to Git** until you pull the guide once and sign in.

::next-release[You can create and share a team guide in House Style, and it tells you when one in Git has changed.]{version="0.3.23"}

## Limits

- Changes made to the guide outside House Style aren't recorded.
- If a writer can't reach the guide folder, such as when offline, House Style lints with the copy it saved the last time it could, and says the date of that copy. With no copy yet, or if the writer no longer has permission to read the folder, it lints with Google's guide, the starter rules and the writer's own changes, and says why. The starter rules come with House Style and are used only without a team guide.
