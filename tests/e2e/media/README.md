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

## Record a clip
1. `powershell.exe -NoProfile -File tests\e2e\vm.ps1 docs-video -Name lint-project-pane`
2. Watch `house-style-<name>\video.mp4` in the folder the run prints, with `captions.vtt`.

## Publish a clip
1. Copy the `house-style-<name>` folder to goingmerry and run `~/bin/yt-publish` on it. It uploads as Private.
2. Make the video public on YouTube.
3. Copy `<name>.webp` to `docs-site\src\assets\videos`.
4. Add `videos-entry.json` to `docs-site\src\data\videos.json`, with the YouTube id filled in.
5. The clips have captions and no sound. Before the first one goes up, change the "Narrated with a synthetic voice"
   line in `docs-site\src\components\Video.astro` for them.
6. Commit the poster, `videos.json` and `media.json`.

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
3. Captions have no colons, semicolons or arrows.
4. Keep Settings and Setup out of clips. They have a key box.
5. `node tests/e2e/media/media.mjs validate` and `node --test tests/e2e/media/media.test.mjs`

Steps: `open`, `click`, `hover`, `type`, `keys`, `select`, `command`, `hook`, `waitPane`, `waitDialog`, `waitBox`,
`sizeDialog`, `close`, `pause`. Crops: `window`, `dialog`, `pane`, `ribbon`, `ribbonStrip`, `menus`, `editor`.

## What every capture has in common
1366x768 at 100%, Flare's default theme, the `DigitalBanking` sample copied to `C:\Docs\DigitalBanking`, the team
guide at `C:\Docs\Team Style Guide` and the same seeded request. `vm\guest\media.ps1` sets this up and removes it.
