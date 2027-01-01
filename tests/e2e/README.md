# End-to-end checks in real Flare

`Run-FlareE2E.ps1` starts Flare on a fresh copy of `corpus\DigitalBanking` for each test in `tests\`, drives
it, and writes `results.json` (plus Flare's state and a screenshot for each failure). The exit code is the number of
failures. It runs on the test VM, through `vm.ps1` (below), never on the PC's own desktop.

Before each test starts Flare, `Test-E2E.ps1` checks it in seconds:
- it parses
- it has no control characters
- its verbs and ribbon labels exist
- every `Assert-E2E` has a condition and a message, and the condition is a true or false value, not a list or pipeline
- the buttons, menu items, tabs, box names and dialog titles it names exist in the plugin's source
- the fixture has its paths and replace text

A test with problems fails as a **preflight failure**, with no Flare launch. Each test run also adds one line
to `history.log` in the guest's `HouseStyle\e2e` folder. On this PC, read `run.log` and `results.json` in the
results folder that `vm.ps1 test` names.

To write a test, copy `tests\lint-menu.ps1`, then prove it with `vm.ps1 test -Test <name>`.
- Assert on the outcome, such as the topic text, the issues listed and any dialog that opened. A screenshot alone tests
  nothing.
- Cover the obvious cases, the empty topic and no open topic included.
- Follow `process/playbook.md`, "Prove a test can fail" in `docs/testing/TEST-DESIGN.md`, and "The Flare VM" below.

Each failure is a **VM failure** or a **test failure**:
- **VM failure:** Flare itself never came up (no main window, or the licensing wizard stuck), or it hung before the
  plugin reported ready. It's retried once. A pass on the retry shows as a warning, and both tries stay in
  `results.json` (`firstTry`).
- **Test failure:** everything else, and it's never retried. That covers Flare being up while the plugin never
  reports ready, a test failing before it starts Flare, and anything after the plugin is ready, hangs included,
  since a fix can deadlock Flare.

Each `results.json` row also has `installSeconds` (empty without `-Install`), `flareStartSeconds`, `queueSeconds`
(empty when unknown), `resolution`, `windowState`, `paneWidth` and `paneHeight`. Flare is maximized at the start of
every run, in the window layout of `flare-layout.panelayoutwpf` (no Dynamic Help), which replaces the VM's saved one. The run-level values repeat on every row, and the Flare fields are empty when the test failed before
Flare started. The pane size is empty when the test never opened the House Style pane.

`timing` says where a row's `seconds` went: `launches` (Flare starts), `readySeconds` (start of Flare.exe to the plugin
ready), `projectSeconds` (then to the project open), `maximizeSeconds`, `stepSeconds` (the test's own steps),
`teardownSeconds`, and `waitSeconds` and `waits` (time inside `Wait-Until`, the starts' waits included). Through
`vm.ps1 test` a row also has `jobSeconds`, the time the host waited for it. `start`, `install`, `test`, `look` and the
docs runs add a line each to `E:\HouseStyle\e2e\vm\timings.jsonl`.

The summary line counts both kinds.

## The Flare VM (`vm.ps1`)

One command tries the working tree, uncommitted changes included, in real Flare on the Hyper-V VM `HSFACTORY`, which
runs Flare 2026. Flare on the VM is activated to 2027-12-07. The Windows evaluation on it ends 2027-03-23 and has one
reset left. The VM has Java, because Flare can't open a topic with an equation (`code-not-changed`) without it.

Run it from the repo with `powershell.exe -NoProfile -File tests\e2e\vm.ps1 <verb>`. Without Hyper-V access (not elevated, not in Hyper-V Administrators) it elevates itself
and passes back output and the exit code. The credential and lock files are in `G:\HouseStyle\vm`.

| Do this | Command |
|---|---|
| Check the VM (exit 1 names each fault) | `status` (`-Json`) |
| Build, install and leave Flare open | `start` (`-Project`, `-Topic`) |
| Rebuild from the tree and restart Flare | `install` |
| Open a topic or another project | `open -Topic Content\billpay\faq.htm` or `-Project folder` |
| Run PowerShell on the VM's desktop | `run -Command "(Get-E2EState).pane.panel.status"` or `-File`, `-TimeoutSec` |
| Screenshot | `shot` (`-Window`, `-Out`) |
| Read and drive Flare's UI | `ui tree\|find\|click\|type\|key` with `-Name`, `-Type`, `-Id`, `-InWindow` |
| End the session and clean the VM | `stop` |
| Run tests | `test -Changed` (below), `test -Test lint-menu,toast` or `test -All -NoAi` (the whole suite is about 40 minutes, so run it in the background) |
| Screenshot a window's states | `look -File tests\e2e\looks\add-rule.json` (below) |
| Save or restore the clean checkpoint | `checkpoint`, `reset` (`-WhatIf` to preview) |

`test` runs tests in the order `-Test` names them. A test failure does not stop the run, since the next test after a failed one starts its
own Flare. A VM or install failure does. A failed test's line is followed by its screenshot (the retry's when it was
retried), or its results folder when there is none.

### Only what the branch changed

`test -Changed` runs the tests this branch added or edited, the tests of the areas its source files are in
([areas.json](areas.json)) and the smoke tests. A change to the harness, the fixture or a project file runs every test.
A file under `src` or `tests/e2e` that no area names runs every test too, and another
unmapped file is listed. `-DryRun` only prints the selection and
uses no VM. Add a path to `areas.json` when a new area has its own tests. `release.ps1` always runs every test.

### Looking through a window

`look` takes a session (`start` first) and a spec, and saves to `E:\HouseStyle\e2e\vm\look-<spec>-<time>` the window as
it opens, each state, the window after every Tab press until the focus comes round, and the window at its smallest
size, with `look.json` listing the sizes and the Tab order. A spec has `open` (the steps that bring the window up),
`title` (part of the window's title, or leave it out for Flare's main window), `states` (each a `name` and `steps`),
`after` (steps to close it), `tabs` (most presses, 40 unless said, 0 for none) and `minSize` (`false` to skip). The
steps are the ones the docs media uses ([media/README.md](media/README.md)). Copy `looks\add-rule.json`. It captures at
the session's 1920x1080 and 100% scale. It can't change the scale, which needs a sign-out on the VM.

When MadCap ships a newer build, Flare asks to update when it starts and tests stall behind the prompt. Press **Skip This
Version** in it on the VM, then run `checkpoint` again.

Loop: `start -As <name>` once, with the same `-As` on every verb after it, then edit, `install`, look (`shot`, `ui`, `run`), and `stop` when done. `run` and `ui` have the
functions under "A test" loaded, and `$Run.Project` is the project Flare has open. Edits you haven't saved in Flare are
lost on `install`.

**Screenshots and older checkouts.** `shot` while someone else holds the VM returns Hyper-V's thumbnail of the screen at
once. A checkout from before turn-taking does not queue: it takes the VM the moment it is free, ahead of those waiting.

**Taking turns.** Every verb that uses the VM waits its turn, first come first served, and says who holds it. Just run the
verb; don't book the VM for a whole job. `-WaitMinutes 0` fails at once instead of waiting, and `status` shows the holder
and who is waiting.

**One Flare across tests.** `test` keeps Flare and its project open from one test to the next. Before each, the harness
saves and closes topics, puts changed project files back from the fixture, writes the test's settings, turns Track Changes
off and has the plugin forget what it remembers (the hook's `reset`, there only for the harness). It starts Flare again
when anything is left, after a failed test, or for a test that asks with `Start-FlareE2E -Fresh` (startup, switching views,
floating or resized windows, a second Flare, anything that can crash Flare). Each row in `results.json` says `flare`
(`reused` or `started`), `restartReason` and `mode`. `-FreshEach` starts Flare for every test. The project copy goes
back to the fixture, `Output` and `Project\Users` included, and a file left open in an editor that is not a
topic restarts Flare.

Known and not covered by the check: the `Analyzer` folder (Flare's index, which it holds open), the clipboard, and the layout Flare holds in memory (pane sizes, open tabs within a
pane, the last view), which it writes to disk itself. A test that depends on either sets it up itself or asks for `-Fresh`.

`release.ps1` runs both ways and lets `-FreshEach` decide until three full checks of three commits matched, with the ai-*
tests included and every test passing in both. After that the health check runs both ways on Sundays, after the daily
check. A difference there puts `release.ps1` back to running both, and `release.ps1 -Status` says so. Run
`vm.ps1 health -Install` once, for the longer time limit.

A test that expects nothing to change waits for the plugin to finish the work rather than for a fixed time: read
`Get-E2EDone edits|saves|watches` before the action, then `Wait-E2EDone`.

**Flare's own settings** (registry key and AppData: saved layout, toolbars, Track Changes) go back to a recorded copy before
each run and each test, so a crashed test leaves nothing on. The first run on a VM records it, and `checkpoint` records it
again. To keep a change made to the VM's Flare by hand, run `checkpoint -As <name>` while your session is still
up, after closing Flare. It takes the VM straight from your session. `stop`, a lease running out and any other run undo
the change.

**Sessions** are leases. `start -As <name>` (or `HOUSESTYLE_VM_AS`) holds the VM under that name, which no other chat uses, and
later verbs with the same name drive it. It ends at `stop`, after `-Minutes` (45) or after `-IdleMinutes` (10) without a
command, and then the guest is cleaned. Start it when you are ready to drive, and `stop` before reading or fixing.

Screenshots and test results go to `E:\HouseStyle\e2e\vm`. AI tests need a key (see "No paid AI" first).
Exit codes are in `Get-Help tests\e2e\vm.ps1`. `test` exits 200 when any test did not run, and names it.

### No paid AI

Until `process/log.md` says that Arthur has allowed paid AI, no run may reach a real model. Never pass `-Live` or `-Record`,
and don't use `local-flare.ps1` or `docs-update -Record`. A made-up key in the shell is found before the real one on this PC, so set it first:

```powershell
$env:ANTHROPIC_API_KEY = $null; $env:HOUSESTYLE_TEST_BIFROST_KEY = "none"; $env:HOUSESTYLE_TEST_BIFROST_URL = "http://127.0.0.1:9"
powershell.exe -NoProfile -File tests\e2e\vm.ps1 test -All -NoAi
powershell.exe -NoProfile -File tests\e2e\vm.ps1 test -Test ai-conversation,ai-conversation-earlier-reply,ai-empty-topic,ai-fix-grammar-learning,ai-fix-grammar-suggestions,ai-rule-replacement,ai-text-view-refused,ai-twin-rewrite
```

`-NoAi` leaves out every `ai-*` test, and the second line brings back the eight that need no real answer. The other eleven have no saved answers
yet. They don't run, and the results say `"no paid AI"` for them. Piece W0.18 makes all this the default.

### The AI key

`vm.ps1 test`, and so `release.ps1`, uses the first of these it finds.

1. `ANTHROPIC_API_KEY` in the shell.
2. `HOUSESTYLE_TEST_BIFROST_KEY` and `HOUSESTYLE_TEST_BIFROST_URL` in the shell.
3. The gateway key kept on this PC. `G:\HouseStyle\vm\config.json` says which file holds it and where the gateway is:
   `{ "ai": { "keyFile": "E:\\path\\to\\key.dpapi", "url": "https://gateway.example" } }`.
   The key file is written with `ConvertFrom-SecureString`, so only the user who saved it can open it.
   If the file names a key that is missing or can't be opened, the run stops. It doesn't move on to `.env`.
4. `ANTHROPIC_API_KEY` in this checkout's `.env`, or the main checkout's.

Some tests check what the plugin does with an answer, not what a live model says, so they replay saved answers.
Most keep theirs in `tests/<name>.recording` and pass it to `Start-FlareE2E -Recording`. `vm.ps1 test -Test <names> -Record`
records those through the gateway and, for each test that passes, puts the recording in the checkout. Read the new files and
commit them. Record again after the prompt, the Google rules or the topic changes. A request with no recorded answer fails
the test, and so does a recording that is missing or has answers nobody asked for. `ai-twin-rewrite`,
`ai-fix-grammar-suggestions`, `ai-fix-grammar-learning` and `ai-conversation-earlier-reply` start the replay gateway
themselves, and their first lines say how their answers were made. `ai-empty-topic` turns AI on so its commands get as far
as reading the topic, and sends nothing. Every other `ai-*` test calls the AI.
The integration tests `RecordedAiTests` and `ConversationRepliesTests` replay some of these answers without Flare, so a change
to a prompt, the Google rules or the linter that changes a request fails the pull request.

**Release checks ask the live model.** Recordings are for the development loop: `test` and `test -Changed` replay them,
and `test -Live` asks the model instead. `release.ps1` (and `-CheckOnly`) always passes `-Live`. A test that the live model
cannot produce reliably says why on a `# Replay-only:` line, replays even then, and is listed with that reason in the
release output. `look` uses no AI answers.

Through the gateway, the AI tests run on `openai/gpt-6-luna` in all three tiers, so the key has to allow it. A test
that checks something particular to a Claude model names it in `-Settings`, for example
`@{ Model = "anthropic/claude-sonnet-5-5" }` (and `FastModel`, `DeepModel`). `ai-default-model` leaves the three names blank, so
House Style picks the model from the gateway's list. With `ANTHROPIC_API_KEY` in the shell or
`.env` in use, the tests run on Claude.

A test can send the gateway key to another provider on the same gateway, such as Custom (OpenAI-compatible), by naming it in
`-Settings`: `@{ Provider = 2; ProviderId = "custom"; BaseUrl = "$env:HOUSESTYLE_TEST_BIFROST_URL/v1"; Model = "..." }`.
This needs the gateway key (1 to 3 above). Never point it at a server the key wasn't made for.

The docs' screenshots and clips are brought up to date with `docs-update` ([media/README.md](media/README.md)).

## AI in the Flare on this PC

For a quick check by hand in the Flare on this PC, with a dev build installed. It turns AI on through the gateway, with
the gateway key kept on this PC (number 3 under "The AI key"). It runs no tests and never touches the VM.

1. Run `powershell.exe -NoProfile -File tests\e2e\local-flare.ps1 -Test`.
2. Restart Flare.

`-Test` sends one request with the installed build. `-Model` picks the gateway model for a build that takes one
(default `openai/gpt-6-luna`). The settings go to the real `%APPDATA%\FlareAI`, also when you run it from the Claude
desktop app, which otherwise sees a private copy of that folder. To turn AI off again, select **AI On** on the House
Style tab.

## Release

Only when the owner asks. `scripts\release.ps1` runs in Windows PowerShell 5.1.

| Do this | Command |
|---|---|
| What is waiting to be released, and whether anything blocks it (no VM, a few seconds) | `scripts\release.ps1 -Status` |
| Release | `scripts\release.ps1` (`-Version x.y.z`, `-DryRun`, `-CheckOnly`, `-NoAi`) |
| Run only the tests with no recent pass on this commit | `scripts\release.ps1 -Rerun` |
| Hold releases, or take a bad one back | `node scripts/release/releases.mjs`, see `.claude/skills/release-house-style/reference.md` |

1. Merge what should ship, then update the main checkout: `git -C E:\HouseStyle\repos\house-style switch main` and
   `git pull`.
2. Run `powershell.exe -NoProfile -File scripts\release.ps1` from that checkout in the background. It takes the whole
   live suite (about 40 minutes) plus the release run (about 10 minutes).
3. It refuses a checkout that isn't `main`, clean and equal to `origin/main`, a commit whose CI has not passed, `changes/` notes that
   break the copy rules, and a hold. It prints
   what will ship and the draft security advisories, runs `vm.ps1 status` and every live test, and starts `release.yml`
   only if every test ran and passed on the plugin build made from that commit. The `ai-*` tests need a key (see "The AI key"). Until paid AI is allowed, use `-NoAi` and the second command under "No paid AI". `-NoAi` leaves them out and
   records that.
4. Tests that failed last time run first, then tests changed since the last release, then the rest. A test failure does
   not stop the others, so one run names every broken test. A VM or install failure stops it.
5. A test gets one rerun per commit. A second failure blocks the release until there is a new commit. A test that
   passed only on its rerun is reported as flaky with both screenshots and the command to file it, here and in
   `-Status`.
6. `-Rerun` skips a test that passed in the last 24 hours with the same commit, plugin build, Flare version and AI
   setting. When every test did, none is run.
7. If `main` moves during the tests, the commit that was tested is still the one released, and `-Rerun` still works on it
   until you pull. The exception is a changed file in `.github/workflows`, because GitHub refuses the tag then. Pull and run the check again.
   If the checkout itself changes during the tests, no pass is saved.
8. The commit that was checked is in `E:\HouseStyle\e2e\vm\release\<time>\release-check.json`, next to the results.
   The result also goes on the commit as its `live-tests` status on GitHub. `release.yml` releases no commit without a success there.
9. After a release it lists what is left to do by hand (advisories to publish, tester reports to close). It does
   neither.

## Health check

The scheduled task `HouseStyleVmHealth` runs `vm.ps1 health` daily at 9:00 as the owner. It sends the owner a Den Den
notice when the VM has a fault or the Windows evaluation or Flare subscription ends within 30 days, updates it when that
changes and weekly while it lasts, and updates and closes it when it clears. While a session or a run holds the VM, only
the faults that outlast it are reported (no such VM, Windows expiry, guest password, disk space).

1. Register or update the task from the main checkout: `powershell.exe -NoProfile -File tests\e2e\vm.ps1 health -Install`
   (`-Uninstall` removes it). It runs the checkout it was registered from, so never register it from a worktree you
   will remove.
2. Run it by hand with `vm.ps1 health`. It exits 1 only when there was something to tell and Den Den couldn't be
   reached; the next run tries again. The last run is in `G:\HouseStyle\vm\health.log`.
3. After renewing Flare, set the new date in `G:\HouseStyle\vm\health.json`:
   `{ "flareSubscriptionEnds": "yyyy-MM-dd" }`.
4. The owner can close a notice at any time.

## How it drives Flare

- **Flare's own UI** (trial dialog, ribbon) through UI Automation, as a writer clicks it. It uses
  [FlaUI](https://github.com/FlaUI/FlaUI) (UIA3, MIT), restored from NuGet by `flaui\FlaUI.Deps.csproj` on first
  use. Every call times out (5 s to connect, 10 s per call), so an unresponsive Flare fails a call instead of
  blocking the run. Inside a wait, a timed-out call counts as "not yet".
- **A heartbeat.** Once the project is open, the hook writes `heartbeat.json` from Flare's UI thread every second,
  listing the open windows. If it's more than 60 s old, or Flare has exited, the run fails at once with "Flare's UI thread stopped
  responding" and names those windows (a modal dialog is the usual cause). It doesn't wait out the full timeout.
- **The issues pane and House Style's dialogs** through `src/FlareAI.Flare/E2EHook.cs`. Their WinForms controls lose
  their roles inside Flare's WPF dock, so UI Automation can't reach them. The hook is off unless Flare starts with
  `HOUSESTYLE_E2E_DIR` set. It then reads `cmd-N.json` files from that folder, clicks the same buttons and menus a
  writer would, and answers with the pane's and dialogs' state. It also points the plugin's settings at the run
  folder, so a run never touches yours.

## A test

A `tests\*.ps1` file takes `-Fixture` and throws on failure. Use the module's functions: `Start-FlareE2E`,
`Send-E2E <verb>` (`open`, `click`, `rowMenu`, `command`, `dialogClick`, `dialogSelect`, `state`, and the verbs below),
`Invoke-Ribbon`, `Invoke-RibbonMenu`, `Wait-PaneDone`, `Get-E2ESetting`, `Test-PaneOnScreen`, `Assert-E2E`. Name AI tests `ai-*` so `-NoAi` skips them and start one with `Start-FlareE2E -Ai`.

### More verbs, state fields and helpers

A verb that fails answers `ok = false` with the message shown, so `Send-E2E` throws it. Verbs named `dialog*` answer at
once. The rest run on Flare's UI thread and answer when they return.

- **`open`** (`arg` a full path) opens a topic or snippet. `Send-E2E` returns once it is Flare's active one, so the next verb
  works on it.
- **`paneFocus`** brings the pane's window forward and puts the focus in the issues list, selecting the first row when
  none is. It returns `focused`, false while a modal dialog is open. Then send keys yourself with SendKeys, so they go
  through Flare's dock as a writer's do.
  `Assert-E2E ((Send-E2E paneFocus).value.focused) "list focused"; [System.Windows.Forms.SendKeys]::SendWait("^{ENTER}")`
  In the By file view the row it selects is the first issue row, not a file heading.
- **`paneRow`** (`arg`) is part of a row's text. A file heading is selected and clicked, which collapses the file or
  expands it again. Any other row is selected, and it works in every view. It returns the row's `text` from before the
  click. Fails "No row {arg}" and lists the rows. `Send-E2E paneRow "billpay\faq.htm"`
  Each row in `pane.panel.rows` also has `heading` (true for a file heading) and `collapsed` (true for a collapsed
  file's heading).
- **`paneType`** (`name`, `arg`) picks `arg` in a pane combo box or types it in a pane text box, by accessible name.
  Fails "No box named {name}" and lists the valid names. `Send-E2E paneType "Errors" -Extra @{ name = "Level" }`
- **`paneMenu`** (`arg`) clicks the item that starts with `arg` in the pane's open menu (Ignore's reasons or the row
  menu). Fails "No open menu" or "No menu item {arg}" (which lists the valid items). `SendWait("{DELETE}"); Send-E2E paneMenu "It's correct"`
- **`paneSize`** (`width`, `height`) sizes the floating pane, or tries the docked one. A docked pane that is already that
  size returns its size without failing. It fails "Flare didn't resize the docked pane." when Flare keeps a different
  size. `Send-E2E paneSize -Extra @{ width = 260; height = 600 }`
- **`paneFloat`** (`width`, `height`, both optional) floats the docked pane as Flare's Float command does and sizes the
  window. Returns `floating`, `width`, `height` (the pane's size afterwards) and `hosts` (the controls that hold it).
  In Flare 22 the pane sits in Flare's WPF dock (`SidebarView < WinFormsAdapter`), where the B3.AppKit float calls do
  nothing, so it returns `floating = false` there. Check `height` and skip a tall-pane check when it didn't grow.
  `Send-E2E paneFloat -Extra @{ width = 300; height = 800 }`
- **paneDrawer** (height, px) sets the height of the details drawer under the list, as if the writer dragged the divider.
  The drawer opens small so the list keeps its rows, so pull it up before reading a long card. Send-E2E paneDrawer -Extra @{ height = 480 }`r
- **`bounds`** (`kind`, `arg`) returns a rectangle on the screen as `x`, `y`, `width`, `height`. Read only: it never
  clicks or changes anything. The tutorial-video runner uses it to move the real mouse. The kinds:
  - `button`: the visible, enabled pane button whose text starts with `arg`. `Send-E2E bounds Change -Extra @{ kind = "button" }`
  - `row`: the issue row whose text contains `arg`, scrolled into view.
  - `summary` and `cardHead`: the count line at the top of the pane and the selected issue's card heading. No `arg`.
  - `box`: the pane control whose accessible name is `arg`, such as `Level`, `Source` or `Issues`. Fails "No control named {arg}" and lists the names.
  - `menuItem`: the item of the pane's open menu (Ignore's reasons or the row menu) whose text starts with `arg`. Fails
    "No open menu" or "No menu item {arg}" (which lists the items). `Send-E2E bounds "Skip" -Extra @{ kind = "menuItem" }`
  - `group`: the section heading in the issue list whose text contains `arg`, scrolled into view. By file it is the file
    heading row. Otherwise it is the list group's header, measured with `LVM_GETGROUPRECT`, which needs visual styles.
    Fails "No heading {arg}" and lists the headings.
  - `toast`: the showing notice, or with `arg` = `action` its action link ("Show Issues"). Fails "No notice is showing".
    No issues pane is needed. `Send-E2E bounds action -Extra @{ kind = "toast" }`
  - `pane`: the whole issues pane, without Flare's title bar above it. No `arg`.
  Unknown kinds fail and list the valid ones.
- **`dialogBounds`** (`title`, `arg`) returns the rectangle of the control in an open dialog whose accessible name is
  `arg`, or else of the button whose text starts with `arg`, the same way. Read only. Fails "No control or button {arg}"
  and lists the names and buttons. `Send-E2E dialogBounds "Send" -Extra @{ title = "Report False Positive" }`
- **`replace`** (`arg` old text, `text` new text) replaces the first match in the active topic as one tracked change,
  as typing does. **`select`** (`arg`) selects the first match. The text must sit in one text run (no markup inside
  it). Both fail "No text {arg} in one text run" or "No topic is open."
  `Send-E2E replace "log in" -Extra @{ text = "sign in" }; Send-E2E select "sign in"`
- **`save`** saves the active topic as Ctrl+S does (check-on-save treats it as the writer's save). Returns `saved`.
- **`saveAs`** (`arg` a full path inside the run's hook folder) makes the next Save dialog in the pane write there
  instead of showing. One-shot. Fails "Save path must be inside the run folder". Pane code calls
  `E2EHook.TakeSavePath()` before its `SaveFileDialog`. Export Issues in a project report uses it (`tests/project-issues.ps1`). `Send-E2E saveAs (Join-Path $run.Hook "issues.csv")`
- **`dialogTab`** (`title`, `arg`) selects a dialog's tab by its text. Fails "No tab {arg}" and lists the valid names.
  `Send-E2E dialogTab "Advanced" -Extra @{ title = "Settings" }`
- **State.** `editor` is `{ path, selection }` for the active topic (the selection cut to 200 characters), null when no
  topic is open. `pane.size` is `{ width, height }`. A dialog's or the pane's `buttons` give check boxes and option
  buttons a `checked` value. `(Get-E2EState).editor.selection`
- **`Invoke-RibbonMenu -Button <label> -Item <label>`** opens a ribbon split button's menu and clicks the item.
  `Invoke-Ribbon` clicks a split button's main part. `Invoke-RibbonMenu -Button "Help" -Item "What's New"`
- **`Get-E2ESetting <Name>`** returns one field of the run's `settings.json`. It refuses `ProtectedApiKey`.
  `Get-E2ESetting LiveCheck`
