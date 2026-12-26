---
title: Add a rule
description: Add a rule to your style guide and see what it finds before you save it.
sidebar:
  order: 1
---

::next-release[You can add a rule from the ribbon, from an issue or from text you select.]{version="0.3.23"}

Every writer can add a rule, without opening the style guide's topics. If only owners can change your guide, your rule goes to them as a request.

## Open Add Rule

Use any of these.

- Select **House Style > Add Rule**.
- Select **Add Rule…** in **Rules**.
- Right-click an issue in the House Style Issues pane and select **Add to Style Guide**. The window starts with the issue's words.
- Select text in a topic, right-click and select **House Style: Add Rule from Selection**.

## Fill in the rule

1. Under **What the rule does**, choose one.
   - **Use a different word or phrase** flags words and can replace them.
   - **Write a term one way** flags other spellings and capitals of a term.
   - **Follow a guideline** is a rule in your own words. It is checked only when AI review is on.
   - **Match a pattern (advanced)** flags text that matches a regular expression.
2. Fill in the words, the term, the rule or the pattern.
3. Choose a **Level** of Error, Warning or Suggestion.
4. Type a **Reason**, a **Bad example** and a **Good example**.
5. Under **Where it applies**, keep **All topics**, or choose **Topics with these condition tags** and check the tags. The rule then applies to text that carries one of those tags, including a tag set on the whole topic. A writer with an older version of House Style gets the rule on every topic.
6. Select **Add Rule**.

## Check the preview

![The Add Rule window filled in to use you instead of the user, with the preview listing the topics the rule finds.](../../../assets/screenshots/add-rule.png)

The **Preview** box shows these before you save.

- How many issues the rule finds in your open project, and the first few of them.
- Whether your bad example is flagged and your good example isn't.
- Whether Google or your team already has a rule for the same words, and which one is used.

A guideline has no preview, because only the AI review checks it.

## Change a rule

Select the rule in **Rules** and then select **Edit Rule…**. A rule keeps its kind, except that you can switch between a different word and a term written one way.

## When your guide has owners

If only the owners can change your guide, the window is titled **Request a Rule** and the button reads **Send Request**. See [Ask for a rule change](/docs/team-style-guide/ask-for-a-rule-change/). Owners approve the request in **Rule Decisions**.
