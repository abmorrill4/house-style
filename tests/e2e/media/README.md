# Docs screenshots and videos

Scripts drive real Flare on the test VM and produce the images and clips the docs use. Run everything from the repo
root on the owner's PC.

It needs `node`, `ffmpeg`, `python`, `ssh` and `sh` on PATH, and the `house-style-video` repo beside this one, in
`<project>\repos\house-style-video`.

## Update the docs media
Do this whenever a change alters what the docs show. While docs work is paused the pull request check only warns about
stale media, and `release.ps1` only lists it. To make both fail again, set `DOCS_CHECKS` to `fail` at the top of `.github/workflows/build.yml`.

1. List what would be done. `powershell.exe -NoProfile -File tests\e2e\vm.ps1 docs-update -DryRun`
2. Run it. `powershell.exe -NoProfile -File tests\e2e\vm.ps1 docs-update -NoPublish`

   It retakes every stale screenshot and clip. For each clip it then voices the narration, uploads the video as
   Private and links it on the docs site. Only new or changed lines are voiced, because voicing costs money.
3. Look at the whole of each screenshot it lists, not only the part the page is about. Look for stray panes, dialogs
   and notices.
4. Look at each `check.png` it lists. Each row is one narration line, at its start and two seconds later. The line
   must still match what happens. If it doesn't, fix it in `clips\<name>.json` and do every step of "Narrate by hand"
   with the same take folder (the part of the `check.png` path before `house-style-<name>`). There is no need to
   record again. The corrected take uploads as a new video.
5. After you have looked at every screenshot and sheet, make each new video Public with step 5 of "Narrate by hand".
   Do it before you merge.
6. Commit what changed under `docs-site\src` (screenshots, posters, `media.json` and `videos.json`) in your pull
   request.
7. After your pull request merges, run `python narrate/narrate.py retire "<full path of this repo>"` from Git Bash
   in the `house-style-video` repo. It makes each replaced video Private. A video that `main` still links is left
   alone, so the live site keeps playing it until then. Do this after "Retake one thing" too.

Options
- `-Only install-first-lint,ribbon` does only those, if they are stale. A screenshot that continues from another
  one also retakes that one.
- `-Record` is for AI answers, below.

### When something fails
- A clip that fails stays stale. Fix the cause and run the command again.
- "line 2 ends at ..." means two narration lines overlap. Shorten a line or move it in the clip's `narration`.
- A shot that fails leaves `<name>-failed.png` in the `raw` folder the run prints.
- If the YouTube login fails, see "Narrate a docs clip" in the `house-style-video` README.

## Frame-stale media
An item's `depends` lists the source files it is about, and its `frame` the ones it only shows around that, such as the
ribbon in a clip about rewriting. When `frame` files only gained or reordered text, such as a new ribbon button, the pull
request passes with a warning. Text removed from or changed in a `frame` file may be a label the take shows, so it counts
as `depends` does.

1. Leave it out of your pull request. `docs-update` on a branch that changes `src` or `styleguide` skips it.
2. After merging, the next VM slot runs `vm.ps1 docs-update` on main's state, on a new branch with nothing else, and
   opens a small pull request. Do it once for all the merges waiting, not once per merge.
3. Do steps 3 to 6 of "Update the docs media".

Until then the `build` run on `main` lists the items in its summary, and `release.ps1` refuses to release once `DOCS_CHECKS` is `fail`.

## Nothing shown differs
A clip or screenshot is stale when its script, a source file in its `depends` list or the text on screen in one of
them has changed. A source file can change with nothing visible changing.

1. `node tests/e2e/media/media.mjs stale` lists what is stale and why.
2. Open the current screenshot, or watch the current video, beside the running product (`vm.ps1 start -As <name>`).
3. Only when everything it shows is the same, run `node tests/e2e/media/media.mjs accept <name>...` and commit
   `media.json`. A name that is both a screenshot and a clip accepts both, so compare both.

`accept` takes only an item whose source files changed. One whose script or text on screen changed has to be retaken.
Don't use it to get past the check without looking. When anything differs, run `docs-update`.

## Retake one thing
- Screenshots, stale or not. `powershell.exe -NoProfile -File tests\e2e\vm.ps1 docs-shots -Only ribbon,rules`. A
  screenshot that continues from another one also retakes that one.
- A clip that isn't stale. `powershell.exe -NoProfile -File tests\e2e\vm.ps1 docs-video -Name <name>`, then every
  step of "Narrate by hand". The retake alone marks the clip current while the site still has the old video.

## Narrate a new clip
1. Add `clips\<name>.json` (see "Add or change a shot or clip").
2. Write its lines in the `narration` list. A retake keeps them.
   - `cue` is the number of a captioned step, and `after` is how many seconds past it the line starts. Start a line
     just before its action.
   - `text` is the caption and the transcript. Add `say` when the voice needs another spelling, such as
     `Press Control Z` for `Press Ctrl+Z`.
   - Write in the second person with Flare's words. Say only what the picture shows. No colons, semicolons or arrows.
3. Record. `powershell.exe -NoProfile -File tests\e2e\vm.ps1 docs-video -Name <name>`. It prints the take folder.
   The step times are in `<take>\raw\events.jsonl`.
4. Follow "Narrate by hand".
5. Add `<Video slug="<name>" />` to its page. A page with a video is an `.mdx` file that imports `Video.astro`. See
   `check-your-writing\lint-a-topic.mdx`.
6. Commit the clip's json, `media.json`, `videos.json`, the poster and the page in your pull request.

## Narrate by hand
Run these from Git Bash in the `house-style-video` folder. `<clip.json>` is the full path of
`tests/e2e/media/clips/<name>.json` here, and `<take>` is the take folder. Put both paths in quotes.

1. `python narrate/narrate.py make <clip.json> <take>` voices, mixes and checks. If a line runs into the next one,
   shorten it or move it, and run it again.
   After any run of `make` that changes a line, do steps 2 to 5 again.
2. Look at `check.png` and listen to `video.mp4` in `<take>\house-style-<name>\narrated`.
3. `python narrate/narrate.py upload <clip.json> <take>` uploads it as Private, as a new video. `link` and
   `publish` stop if the take was narrated again since its upload.
4. `python narrate/narrate.py link <clip.json> <take>` writes the entry in `videos.json` and copies the poster.
5. `python narrate/narrate.py publish <clip.json> <take>` makes it Public. A Private video doesn't play on the site.

## AI answers
Shots and clips that use AI replay the answers saved in `ai-recordings`.
1. Add `-Record` to `docs-update`, `docs-shots` or `docs-video` the first time, and after a prompt or the sample
   topic changes.
2. `-Record` uses the gateway key kept on this PC (see "The AI key" in `tests\e2e\README.md`).
3. Read the new files in `ai-recordings`, then commit them.

## Checks in a capture script
Decide from what Flare reports, such as the open panes or dialogs. Don't decide from the color of one pixel.

## Add or change a shot or clip
1. Shots are in `shots.json`, clips in `clips\<name>.json`, and what each starts with is in `setups.json`.
2. List in `depends` the source files that draw what is shown.
3. Captions and narration have no colons, semicolons or arrows.
4. Keep Settings and Setup out of clips. They have a key box.
5. `node tests/e2e/media/media.mjs validate` and `node --test tests/e2e/media/media.test.mjs`

Steps: `open`, `click`, `hover`, `type`, `keys`, `select`, `command`, `hook`, `waitPane`, `waitDialog`, `waitBox`,
`sizeDialog`, `widenPane`, `close`, `pause`. Crops: `window`, `dialog`, `pane`, `ribbon`, `ribbonStrip`, `menus`,
`region`.

## What every capture has in common
1366x768 at 100%, Flare's default theme, the `DigitalBanking` sample copied to `C:\Docs\DigitalBanking`, the team
guide at `C:\Docs\Team Style Guide` and the same seeded request. `vm\guest\media.ps1` sets this up and removes it. It
also signs tracked changes as `Writer` (initials `WR`) while it captures.
