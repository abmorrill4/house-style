---
title: Fix install and update problems
description: Setup stops with an error, the House Style tab is missing, or updates don't arrive.
sidebar:
  order: 2
---

If Setup fails, the black window shows a line that starts **ERROR** and waits. Read it before you press a key. Then find that message below.

## "Flare is running"

Save your work, close Flare completely, and run **HouseStyle-Setup.exe** again.

## "No MadCap Flare installation found"

House Style needs MadCap Flare 2026 installed under **Program Files\MadCap Software**. Install Flare, and then run Setup again.

## "Flare already loads House Style from ... which belongs to another install"

Another Windows user on this computer installed House Style. You may see this as **Linking Flare's Plugins folder failed** instead. House Style supports one Windows user per computer. To move it to your account, close Flare, open **Command Prompt** as administrator, run this command, and then run Setup again. For another Flare version, change the folder name.

```bat
rmdir "C:\Program Files\MadCap Software\MadCap Flare 22\Flare.app\Plugins\FlareAI"
```

## "Linking Flare's Plugins folder failed"

Setup couldn't connect Flare to House Style in the separate administrator window, which closes before you can read why. The usual cause is that another Windows user on this computer installed House Style. Follow the steps under **"Flare already loads House Style from ..."** above. If nobody else installed it, close Flare, run Setup again, and ask your IT department if it still fails.

## "Elevation was cancelled or failed"

The first install needs administrator approval once. Run Setup again and select **Yes** when Windows asks. If you can't approve it, ask your IT department to.

## The House Style tab is missing

- Select **File > Options > Plugins**, and check that House Style is enabled. If the tab still doesn't appear, restart Flare.
- Switch to the Ribbon interface with **View > Interface**.
- Close Flare and run **HouseStyle-Setup.exe** again.

## Updates are paused or not available

**Diagnostics…** in **House Style > Settings > Advanced** says why updates are off.

| It says | What to do |
|---|---|
| **paused: your install uses an older folder layout** | Download the latest **HouseStyle-Setup.exe**, close Flare and run it once. |
| **not available: this copy was installed by hand** | Download **HouseStyle-Setup.exe**, close Flare and run it once. |
| **turned off in Settings** | Check **Keep House Style up to date** on the **Advanced** tab of Settings. |

## "House Style couldn't download" a new version

You stay on your version, and it works as before. Check your network or VPN. House Style tries again the next day.

## An update didn't install

You stay on your version, and it works as before. Select **Details** on the notice to see why. House Style tries again with the next update. To install it now, download **HouseStyle-Setup.exe**, close Flare and run it.
