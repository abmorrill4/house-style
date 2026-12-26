# Docs screenshots and videos

Scripts drive real Flare on a test VM and produce the images and clips the docs use. Run everything from the repo
root on the owner's PC. It needs `node` and `ffmpeg` on PATH.

## Retake screenshots
1. `powershell.exe -NoProfile -File tests\e2e\vm.ps1 status`
2. `powershell.exe -NoProfile -File tests\e2e\vm.ps1 docs-shots -DryRun`
3. `powershell.exe -NoProfile -File tests\e2e\vm.ps1 docs-shots`, or `-Only ribbon,rules` for some of them.
4. Look at every changed image in `docs-site\src\assets\screenshots`.
5. Commit the images and `docs-site\src\data\media.json`.

A shot that fails leaves `<name>-failed.png` in the run's `raw` folder, which the run prints.

## Make a clip
Narration, upload and linking use `narrate/narrate.py` in the `house-style-video` repo. Run those commands from Git
Bash in that repo's folder. `<clip.json>` is the full path of `tests/e2e/media/clips/<name>.json` here, and `<take>` is
the take folder that step 1 prints on its last line. Put both paths in quotes.

1. Record. `powershell.exe -NoProfile -File tests\e2e\vm.ps1 docs-video -Name lint-project-pane`
2. Watch `<take>\house-style-<name>\video.mp4`. It has no sound.
3. Write the lines in the clip's `narration` list. A retake keeps them. A new clip needs them written.
   - `cue` is the number of a captioned step, and `after` is how many seconds past it the line starts. Start a line
     just before its action. The step times are in `<take>\raw\events.jsonl`.
   - `text` is the caption and the transcript. Add `say` when the voice needs another spelling, such as
     `Press Control Z` for `Press Ctrl+Z`.
   - Write in the second person with Flare's words. Say only what the picture shows. No colons, semicolons or arrows.
4. Voice, mix and check. `python narrate/narrate.py make <clip.json> <take>`
   - Only new or changed lines are voiced. Voicing costs money.
   - If a line runs into the next one, shorten it or move it, and run the command again.
5. In `<take>\house-style-<name>\narrated`, look at `check.png` (each row is one line, at its start and two seconds
   later) and listen to `video.mp4`.
6. Upload as Private. `python narrate/narrate.py upload <clip.json> <take>`. If the login fails, see "Narrate a docs
   clip" in that repo's README.
7. Link. `python narrate/narrate.py link <clip.json> <take>`. It writes the entry in `docs-site\src\data\videos.json`
   and copies the poster.
8. For a new clip, add `<Video slug="<name>" />` to its page. A page with a video is an `.mdx` file that imports
   `Video.astro`. See `check-your-writing\lint-a-topic.mdx`.
9. Commit `videos.json`, the poster, `media.json` and the page in a pull request.
10. Publish. Watch each video on YouTube, then `python narrate/narrate.py publish <clip.json> <take>`. Merge the pull
    request after that, because a Private video doesn't play on the site.

## AI answers
Shots and clips that use AI replay the answers saved in `ai-recordings`.
1. Add `-Record` the first time, and after a prompt or the sample topic changes.
2. `-Record` uses the gateway key kept on this PC (see "The AI key" in `tests\e2e\README.md`).
3. Read the new files in `ai-recordings`, then commit them.

## Find what is stale
`node tests/e2e/media/media.mjs stale`

A shot or clip is stale when its script, a source file in its `depends` list or the text on screen in one of them has
changed. The docs build prints the list as warnings.

## Change or add a shot or clip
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
guide at `C:\Docs\Team Style Guide` and the same seeded request. `vm\guest\media.ps1` sets this up and removes it. It also signs tracked changes as `Writer` (initials `WR`) while
it captures.
