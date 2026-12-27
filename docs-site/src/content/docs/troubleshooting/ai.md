---
title: Fix AI problems
description: A rejected key, rate limits, an unreachable gateway, and the AI review being off.
sidebar:
  order: 3
---

Start with **Test connection**. Select **House Style > Settings**, and on the **AI** tab select **Test connection**. The result says what to check.

## "AI is off" or "AI review is off"

Select **AI Off** on the **House Style** tab to turn AI on. You can also choose how to use AI on the **AI** tab of Settings. If you have no key yet, House Style opens that tab so you can add one.

## "Rejected the key"

Paste the whole API key or gateway key again, with no spaces, on the **AI** tab of Settings.

## "Isn't allowed to use this model" or "doesn't allow this model"

- With your own key, pick another model on the **AI** tab of Settings, or check the key's permissions.
- With a gateway, ask your gateway admin to allow the model for your key, or pick another model on the **AI** tab of Settings.
- If your style guide sets the models, its `FlareAI/models.json` wins over your Settings. Ask the style guide owner to change it.

## "Rate limit or credit is used up" or "budget or rate limit is used up"

Wait a while and try again. With your own key, check billing for that key. With a gateway, ask your admin to raise the limit.

## "Can't reach Anthropic" or "Can't reach the gateway"

The message ends with the reason.

- If the reason is **its name wasn't found**, check the spelling of the **Base URL**.
- If the reason is **it didn't answer in time**, check your network or VPN. You can raise **Timeout (s)** on the **Advanced** tab.
- If the reason is **the connection was refused**, check the address and port, and your network or VPN.
- If the reason is **the secure (TLS) connection failed**, ask your admin whether your computer trusts the gateway's certificate.

## "Nothing answered at that gateway address"

Check the **Base URL** on the **AI** tab with your gateway admin.

## "The address redirects"

Change the **Base URL** to the final address. Your admin can tell you what it is.

## "Sent back an answer that couldn't be read"

Try again. With a gateway, a proxy or firewall may be in the way, so check the **Base URL** too.
