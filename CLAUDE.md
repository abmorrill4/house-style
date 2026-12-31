# CLAUDE.md: House Style (MadCap Flare plugin)

House Style lints and rewrites Flare topics against a layered style guide (Google, then the team's rules, then the open
project). It's a public repo (`abmorrill4/house-style`), it auto-updates every install, and its site is
gethousestyle.com. This file is for development sessions. Area notes load on their own when you work there:
`src/FlareAI.Flare/CLAUDE.md`, `src/FlareAI.Core/Update/CLAUDE.md`, `tools/feedback-worker/CLAUDE.md`.

## The loop
The owner asks for a change in chat and you make it. What you merge goes to writers by itself once every live test passes,
so merge only what is finished ("Releases").
| Step | What you do | Command |
|---|---|---|
| 1. Branch | A short branch from `origin/main` | `git fetch origin; git switch -c <topic> origin/main` |
| 2. Change | Code, tests, and a `changes/<name>.md` note if writers will notice | |
| 3. Fast check | Obvious cases first, then build, the narrowest tests and everything, all offline on this PC | `dotnet build`, `dotnet test`, `pwsh scripts/test.ps1` |
| 4. Live check | In real Flare on the test VM, run the live tests you add or edit and the three quick ones, or all of them after a package update. `-Changed` picks them. Name others with `-Test` when you doubt something. Don't go there to find out what already fails offline. Repeat from step 2 until it's right | `vm.ps1 test -Changed` (or `-Test <names>`), see below |
| 5. Pull request | Push and open it | `git push -u origin <topic>; gh pr create` |
| 6. Review | A fresh-context subagent review (the `pre-merge-review` skill). The reviewer builds, runs and tries to break the change. Fix what it finds and review again if the change grows. A fault found twice means stop and rethink the design, not patch again | |
| 7. Docs media | Only after the review passes. If the change alters what the docs show, retake the screenshots and clips, look at every one, then publish and commit. The pull request check warns until you do (see "Docs site"). Items whose only stale part is their frame (the ribbon around what they show) are retaken on main after merge. A code fix this step forces gets a narrow review of that fix. Retaken media alone does not | `vm.ps1 docs-update -NoPublish`, see `tests/e2e/media/README.md` |
| 8. Merge | After the required checks pass. A change to updates, the installer, signing or the release steps also waits for the owner's yes, because a broken updater can't be fixed by an update. Read the security scan too and fix what it finds first, though GitHub does not require it. After merging, make the videos a retaken clip replaced Private. If the merge left frame-stale media, the next VM slot runs `vm.ps1 docs-update` on main's state in a small pull request, at most once per batch of merges (`tests/e2e/media/README.md`) | `gh pr checks <n>; gh pr merge <n> --merge` |
| 9. Release | Nothing to do. The release job runs every live test and releases. If they fail on your change, fix it or take it out | `node scripts/release/releases.mjs status`, see "Releases" |

**Live check.** Real Flare runs only on the Hyper-V VM `HSFACTORY`. Never run
`tests\e2e\Run-FlareE2E.ps1` or `scripts\run-flare.ps1` on the owner's desktop. They take over Flare and the mouse.
Agents share the one VM, so run `status` first and wait if it's in use.
Run `powershell.exe -NoProfile -File tests\e2e\vm.ps1 <verb>`: `status`, `start`, then `shot`, `ui`, `run`, `open` and
`install`, and `stop` when done. A session has a name of your own (`-As <name>` on every verb of it). `test -Test lint-menu,toast` or `test -All -NoAi` runs the live
tests. Add one in `tests/e2e/tests` for behavior you changed. Options and exit codes are in `tests/e2e/README.md`.

## Start of every session
1. **Work in the main checkout `E:\HouseStyle\repos\house-style`.** Sessions start in `E:\HouseStyle`. Add a worktree
   (`git worktree add ..\worktrees\<topic> -b <topic> origin/main`) only when another session is working in parallel, and remove it once its PR merges. A review also gets its own detached worktree, removed after the review. Planning and design work go in the Log Pose vault, never in a worktree.
2. **Continuing earlier work?** Read the `Now` section of its card in the Log Pose vault (the SessionStart hook lists
   the cards) and check it against `git log` and `gh pr view`.
3. **Ending or switching chats,** rewrite the `Now` section of each card you touched.

## Tests and claims
Detail is in `docs/testing/TEST-DESIGN.md`.
- **A change to what the UI shows starts with a picture.** Before building a new control, menu or layout, show the owner a render or screenshot of it and wait for a yes.
- **What a reviewer needed a harness to find becomes a committed test.** Hangs, slow paths and stale state need a check the author runs in a minute, before review.
- **Never raise a timeout, watchdog or budget to get a pass.** Slower is a finding. Measure it against `main` and say so.
- **Obvious cases first.** Every feature has a few that run offline and pass before any VM run.
- **Test what must not happen.** Include correct text built to trip the change and near misses, not only the error.
- **Prove a test can fail.** Break the behavior once and see it fail.
- **Undecided means fail.** A missing recording, a skipped check or a swallowed error fails the run.
- **Nothing that worked before may stop working.** For text extraction, block selection, the linter core or other shared
  paths, lint the corpus before and after and explain every changed finding.
- **Guards cost something.** Measure what each guard or filter discards as well as what it stops. Drop nothing silently.
- **Measure on real text at real error density.** Planted errors are for regressions only.
- **A number travels with its set, size, interval and what was tuned on it.** Use the `measure-quality` skill. Call a
  small lead noise, and keep a set nobody reads or tunes on.
- **The pull request build calls no live model.** Run live trials by hand, when grammar or prompt code changes, and say
  what each cost.
- **Correct yourself.** When a result you reported turns out wrong, say so plainly in your next message.

## Fast checks by area
Run the check for the area you changed before you ask for a review. Each runs offline in about a minute or less. `--filter "FullyQualifiedName~FastCheck"` on a test project runs all of its checks.
| Area | What it shows | Command |
|---|---|---|
| Long text: the linter, the grammar checks without AI, diffs and validation | A step that takes far longer than its text grew. Add a step to `LongTextFastCheck` when you add one that reads a whole paragraph or topic | `dotnet test tests/FlareAI.Core.Tests --filter "FullyQualifiedName~LongTextFastCheck"` |
| The linter | A long-running engine that gives different issues from a new one after rules, the glossary or the guide change, and odd text that throws or hangs | `dotnet test tests/FlareAI.Core.Tests --filter "FullyQualifiedName~LinterFastCheck"` |
| Team guide, guide requests, feedback folder and guide copy | An operation that throws, writes in the wrong place or loses a file when the shared folder is missing, locked or holds broken files. Add an operation to its list when you add one that takes a shared folder | `dotnet test tests/FlareAI.Core.Tests --filter "FullyQualifiedName~TeamFolderFastCheck"` |
| Model clients and model lists | A call that hangs, a bad reply shown as an answer or as a raw error, and Stop not ending a wait, against a local server that misbehaves | `dotnet test tests/FlareAI.Core.Tests --filter "FullyQualifiedName~ModelClientFastCheck"` |
| Review, Change, Ignore, undo and Fix Grammar | A pane that disagrees with the topic or with a new pane after a long mixed run of Change, Ignore, Lint Again, undo, redo and Fix All | `dotnet test tests/FlareAI.Integration.Tests --filter "FullyQualifiedName~ReviewFastCheck"` |
| Windows other than the Issues pane (Fix Grammar, Ask AI, Insert, Settings, the rule and report dialogs) | A window that stands still while its work runs, and a window closed while its work is still running that throws or leaks. A window that only pauses for a few seconds passes. `HOUSESTYLE_FASTCHECK_LONG=1` runs the long version | `dotnet test tests/FlareAI.Flare.Tests --filter "FullyQualifiedName~DialogsFastCheck"` |

## Flare questions: look them up
Before you write or change anything that touches Flare itself (the plugin API, ribbon, menus, panes, the editor, topic
XML, tracked changes, or how a Flare feature behaves), use the `flare-dev` skill (`.claude/skills/flare-dev`; from a
chat started in `E:\HouseStyle`, read its `SKILL.md` directly). It sends
you to `docs/api-dump.txt`, `docs/flare-api-notes.md` and the local copy of MadCap's Flare 2026 documentation, in that
order, then to a real-Flare test. Don't answer from memory or a fresh web search. Add what you learn to
`docs/flare-api-notes.md`.

## Map
| Path | What it is |
|---|---|
| `src/FlareAI.Core` (net40) | The Flare-agnostic engine. `Style/` holds the guide, the linter (`StyleEngine`, `GuideLayer`) and the rule catalog. `Actions/` holds the review, rewrite, team, requests and feedback code (`ActionRunner`, `ReviewSession`, `Team`, `GuideRequests`). `Editing/` holds XHTML validation and diffs. `Llm/` holds the Anthropic and gateway clients. `Settings/` holds DPAPI settings and first run. `Feedback/` holds the reports. `Update/` holds the self-update code. |
| `src/FlareAI.Flare` (net48) | The plugin: ribbon (`Plugin.cs`, `Commands.cs`), the editor bridge (`FlareDocumentAdapter`), WinForms UI (`UI/`), `whats-new.md`. |
| `styleguide/` | The bundled guide project. `Google/` is generated, so never edit it by hand. `Company/` holds the starter team rules. |
| `tools/` | `FlareAI.Mcp` (the engine over MCP), `FlareAI.Updater` (swaps installs), `feedback-worker` (Cloudflare Worker), and dev tools that don't ship: `Bench`, `GuideCompiler`, `Labeler`, `CorpusKit`, `Scoring`, `RefStubs`, `FixtureGen`, `google-style`. |
| `tests/` | `FlareAI.Core.Tests` (unit), `FlareAI.Integration.Tests` (end to end over `TestKit`'s fake editor, recorded LLM and workspace), `RuleFixtures` (one fixture per lint rule, a ratchet), plus GuideCompiler, Labeler, Scoring and Flare tests. |
| `corpus/` | About 1,940 test topics, generated and from real documentation, for Bench and the integration tests. This is data. Don't read it wholesale. |
| `scripts/` | Bootstrap, install, run Flare, package, the release steps (`release.ps1`, `release/`), Confluence publisher. |
| `site/` | gethousestyle.com: static GitHub Pages, deployed by `pages.yml` on pushes to `main`. |
| `docs-site/` | The documentation site (Astro Starlight), published at gethousestyle.com/docs/ by `pages.yml`. See "Docs site" below. |
| `PLAN.md` | The original plan and architecture notes, at the repo root. |
| `docs/` | `flare-api-notes.md` (verified Flare behavior), `api-dump.txt` (the real API, authoritative), `testing/`, `release-notes/`. The writers' user guide is in `docs-site/`. |
| `../../planning/` | Outside the repo and not git tracked: bulk research data (the Flare docs copy, videos, screenshots, scripts). Planning notes live in the Log Pose vault. The main checkout lives at `<project>/repos/house-style`. |

## Hard constraints
- **Runtimes and idioms.**
  - `FlareAI.Core` targets **net40**. `FlareAI.Flare` targets **net48**, because Flare's `B3.PluginAPIKit.dll` is
    .NET 4.8.
  - Use old-runtime idioms in both. Not allowed: `async`/`await`, `HttpClient`, `ValueTuple`, `System.Text.Json`.
    Use instead: `HttpWebRequest`, Newtonsoft.Json, and `ThreadPool` or `BackgroundWorker`.
  - C# 7.3 syntax is fine.
- **Core is portable.** `FlareAI.Core` never references `B3.PluginAPIKit`, WPF or WinForms. Flare types stay in
  `src/FlareAI.Flare`.
- **Every DOM write goes through `IDocumentAdapter`** as one tracked, undoable change. Use `ReplaceBlocks(...)` for
  validated block rewrites and `Edit(op, () => ReplaceSpan(...))` for word fixes. Never write an unvalidated
  fragment.
- **Style rules live only in a style guide project:** the bundled one, the team's, or the docs project's variables,
  glossary and StyleGuide. Never put them in prompts or C#. Google rules change through `Company/` Rule/Setting rows,
  or through a recompile with `tools/FlareAI.GuideCompiler`.
- **Nothing extra at runtime.** Everything ships in the plugin folder, with no Python, uv or Vale at runtime.
  `StyleEngine` is the linter.
- **The API key never appears in logs, output, reports or commits.** Settings store it with DPAPI, and
  Settings is the only place the plugin takes a key from: it reads no environment variable or file for it. The e2e
  harness takes its key from the shell, the gateway key kept on this PC or the git-ignored `.env` (order in
  `tests/e2e/README.md`) and writes it, DPAPI-protected, into the test run's own settings.

## Security invariants (from the 2026-10-22 audit)
- **Shared folders are untrusted input.** That covers the team guide, the feedback folder and its `requests\`
  subfolder. Any writer can drop files there.
  - Never take a path, id, command or authorization decision from a shared file without validating it.
  - Request ids must match `GuideRequests.IsValidId`.
  - Project exceptions apply only from this machine's own ledger copy.
  - Never touch a UNC path that came from shared data.
- **Never run git in a guide folder.** Read a clone's state as files (`Actions/GuideClone`). git starts only through
  `Actions/GitProcess`, from an empty folder outside any repository, and gets nothing from a guide folder but a
  validated https address and branch name.
- **Updates must be signed, and only `release.yml` makes them.** Don't weaken `UpdateStager`'s signature check or the
  `contents: read` default in `build.yml` (see `src/FlareAI.Core/Update/CLAUDE.md`). Releases
  come only from commits on `main` that passed every live test. What protects them: the `release` environment deploys only from `main` and holds the signing keys, the
  Azure login and the RSA key sit in separate jobs (`sign`, `sign-exe`, `rsa`), `publish` holds no secrets, and the
  tag ruleset blocks moving or deleting `v*` tags. CI fails if another workflow uses `environment: release`,
  `pull_request_target` or `workflow_run`. No agent ever holds a token. Don't add another way to tag.
- **The repo is public, so vulnerabilities go to private advisories, never public issues.** Use
  `gh api repos/abmorrill4/house-style/security-advisories`. Publish the advisory with the release that fixes it.
  Hardening items with no exploit path can be public issues labeled `security`.
- **Model output is data.** It reaches the document only through the validators in `Editing/`.

## Docs site (`docs-site/`)
The writers' user guide is Markdown in `docs-site/src/content/docs/<section>/` (Get started, Check your writing, AI assists,
Team style guide, Settings and privacy, Troubleshoot). `pages.yml` builds it into `site/docs/` and writes a redirect for
each old `/guide/` page (`docs-site/scripts/guide-redirects.mjs`).
- **Run it.** `cd docs-site; npm ci; npm run dev`. `npm run build` also fails on a broken link or anchor, generated pages
  included (`scripts/check-links.mjs`, no requests to other sites). `npm test` tests the scripts. Node is pinned in the workflows.
- **Add a page.** Add a `.md` file in a section folder with `title`, `description` and `sidebar.order`. User pages follow
  "Writing copy" below and contain no repo paths, test talk or developer terms. Check a feature page against the source before you write it.
- **Generated, never edit.** `docs-site/scripts/sync.mjs` builds `reference/` (every rule, from `styleguide/`), `release-notes.md`
  (GitHub releases, `docs/release-notes`, `whats-new.md`) and `dev/quality` and `dev/developers` (copied from `docs/testing`,
  `PLAN.md`, `docs/flare-api-notes.md`, `docs/dev` and `CLAUDE.md`). Change the source file. The contributor area `/docs/dev/`
  is kept out of the navigation, the search and llms.txt, and is linked only from the footer.
- **Pull request checks** (`build.yml` jobs `docs` and `docs-copy`, both part of the required `build` check):
  - While docs work is paused, `check-labels.mjs`, `check-label-changes.mjs` and `media.mjs stale` only warn. Their
    findings show as warnings on the pull request and the check passes. To make them fail again, set `DOCS_CHECKS` to
    `fail` at the top of `build.yml`.
  - `check-labels.mjs`: every bold or quoted name on a user page is in the product's source. Fix the page. For a name
    that belongs to Flare, Windows or another product, add `name | reason` to `docs-site/ui-labels-allow.txt`.
  - `check-label-changes.mjs`: a change that removes or rewords a string a user page names also edits that page, or the
    pull request gets the `docs-ok` label.
  - `lint-docs.mjs`: House Style's own checker finds nothing on the user pages, the roadmap or the home site. Names in bold or
    quotes are skipped. `docs-site/lint-guide` adds rules for these pages only, such as no colon joining clauses.
  - `check-next-release.mjs` only warns.
  - `tests/e2e/media/media.mjs stale` lists the screenshots and clips that are out of date. Run `vm.ps1 docs-update`. When
    only a source file changed and you compared the take with the product, `media.mjs accept <name>` keeps it
    (`tests/e2e/media/README.md`). A failed build on `main` blocks a release, so once `DOCS_CHECKS` is `fail`, stale
    media on `main` does too.
    Frame-only staleness (a file in an item's `frame`, not its `depends`) only warns, here and on `main`, where the build's
    summary lists it. `release.ps1` blocks on all stale media once `DOCS_CHECKS` is `fail`, and only lists it before then. After merging a change that leaves it, the next VM slot
    runs `vm.ps1 docs-update` on main's state in a small pull request, at most once per batch of merges.
- **Features not released yet.** On the page, under the heading, add
  `::next-release[Lint Project runs with no topic open.]{version="0.3.23"}` (one short sentence, at most one note on a
  page, and the next version after the latest tag). It says "Coming in the next release" and disappears from the first build after that version is out. The page deploys from
  `main`, so write it in the same pull request as the feature.
- **If a deploy of `main` fails,** nothing tells anyone but GitHub's own email. See `gh run list -w pages`.

## Build and test
```powershell
powershell.exe -File .\scripts\bootstrap.ps1   # first run on a machine (Windows PowerShell 5.1)
dotnet build FlareAI.sln -c Debug
dotnet test tests/FlareAI.Core.Tests --filter "FullyQualifiedName~<Area>"   # fast, about 20 s for the whole project
dotnet test tests/FlareAI.Integration.Tests --filter "FullyQualifiedName~Governance" # end to end, about 2 min for the whole project
pwsh scripts/test.ps1                                                        # the whole suite, about 6 min after the build. Run it before you push
.\tools\FlareAI.Bench\bin\Debug\net48\FlareAI.Bench.exe --no-ai              # lint the corpus against ground truth (CI bench gate)
```
- **Rule and guide changes** also need `RuleFixtures` and the bench gate. If a change is meant to move bench numbers, update the baseline with `--update-baseline`.
- **CI** (`build.yml`) runs on windows-latest against the `ref/` stubs, because `lib\B3.PluginAPIKit.dll` is absent
  there. If you use a new Flare API member, regenerate the stubs (see `src/FlareAI.Flare/CLAUDE.md`).
- **Security scanners** run in `.github/workflows/security.yml` (not a required check). Locally:
  `gitleaks git . --redact` (history) or `gitleaks dir . --redact` (working tree),
  `zizmor --persona auditor --min-severity medium .github`, `actionlint`,
  `osv-scanner scan source --lockfile tools/feedback-worker/package-lock.json --lockfile docs-site/package-lock.json`, and
  `dotnet restore FlareAI.sln` then `dotnet list FlareAI.sln package --vulnerable --include-transitive` for NuGet.
  Settings are in `.gitleaks.toml` and `.github/zizmor.yml`.

## Git, GitHub and releases
- **Branches and PRs.** One branch and PR per task into `main`, merged with merge commits (no auto-merge). Required
  checks are `build` and `feedback-worker`. Commit messages are a short summary line plus a body listing what changed and why.
- **Issues** use labels `hold-releases` (it stops every release, see "Releases"), `bug`, `enhancement`, `trust`, `pilot`, `security`, `ready-for-release`, at least one `area:*`
  label, plus one origin label: `from:tester`, `from:owner` or `from:research`.
- **The roadmap** is the project board at https://github.com/users/abmorrill4/projects/2. There are no phases,
  milestones or themes. Every open issue has its own `When` (Now, Next, Later) on the board, and its `area:*` label puts it in a product area.
- **Release notes.** CI fails a PR that changes `src/` or `styleguide/` without a `changes/<name>.md` note
  (`changes/README.md`) unless it has the `no-notes` label. A hand-written `docs/release-notes/x.y.z.md` goes first.

### Releases
- **Releases go out by themselves.** Every 30 minutes a job on the owner's PC (`scripts/release/auto.ps1`) looks for a merged change with a `changes/` note.
  It runs `scripts/release.ps1`, which runs every live test on main's newest commit and starts `release.yml` for that commit only if they all pass.
  There is at most one release every four hours. Main may move on meanwhile. The commit that was tested is the one that ships.
  Never start `release.yml` directly, and run `release.ps1` by hand only when the owner asks.
- **Holding them.** When the owner says to hold releases, run `node scripts/release/releases.mjs hold --why "..."`. It opens an issue labeled `hold-releases`, and nothing goes out while one is open. Run `lift` only on the owner's word. The reason is public.
- **A bad release.** Run `releases.mjs withdraw 0.3.25 --to 0.3.24 --why "..."` at once. New downloads and update checks get the older version again, and releases are held by an issue. A copy that already has the bad version needs a fix with a higher number. Put "Fixes #" and that issue's number in the pull request that fixes it. Merging it lifts the hold, and the fix goes out without the four-hour wait. A commit merged before the withdrawal is never released, because it has the fault too. If main has the fix already, close the issue and merge anything. A session that may not change releases gets only as far as the hold and says how to finish.
- **Failed live tests** hold back every release until a new commit. Fix the change that broke them or revert it, before other work.
- **One kept Flare.** Live tests share one Flare (`tests/e2e/README.md`). Until three full checks of three commits, AI tests included,
  match a run with a Flare per test with every test passing in both, `release.ps1` runs both, the per-test run decides, and a check takes nearly twice as long.
- **What is waiting.** `releases.mjs status` says what waits and why, from anywhere. `release.ps1 -Status` on the PC adds draft advisories and the last check's results.
- **A failed check** names every failed test. A test gets one rerun per commit (`-Rerun` runs only what has not passed). The job makes that rerun itself. Two failures block the release until a new commit. A test that passed only on its rerun is flaky: file it with the printed `gh issue create` command and find why. Details are in `tests/e2e/README.md`.
- **The VM health check** (`tests\e2e\vm.ps1 health`) runs daily from the `HouseStyleVmHealth` task on the owner's PC and tells the owner through Den Den. After a Flare renewal, update `G:\HouseStyle\vm\health.json`.
- **Nobody has to watch the job.** `releases.mjs tell` reads GitHub and the history, not the job, so a release that has waited a day is told to the owner whatever stopped it, the PC being off included. The VM health check says so too.
- **Options.** `release.ps1 -Version x.y.z` picks the version (default is the next patch). `-DryRun` makes a draft release and deletes it.
  Watch with `gh run watch <id> --exit-status`, retry with `gh run rerun <id> --failed`, then publish any advisories it fixes.
- **What it does.** It refuses a commit that isn't on main, that CI or the live tests haven't passed, or while releases are held. It signs the `FlareAI.*` DLLs and EXEs and `Install.ps1` with Azure Artifact Signing, builds
  `HouseStyle-<ver>.zip` and `HouseStyle-Setup.exe` (signed), signs `checksums.txt` with the RSA key, verifies and publishes. Publishing creates the tag, so a failed run burns no version. Never push a tag yourself.
- **Signing needs** the `release` environment's secrets (`AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_CLIENT_ID`,
  `SIGNING_ACCOUNT`, `UPDATE_SIGNING_KEY`) and variables (`SIGNING_ENDPOINT`, `SIGNING_PROFILE`). The signing identity
  expires 2027-11-06. Renew it before then, or releases stop. The Azure federated credential trusts only
  `environment:release` of this repo.
- **The signing key backup is on the owner's machine,** DPAPI-encrypted at
  `%APPDATA%\HouseStyle-release\update-signing-key.dpapi`. Never print it, copy it or commit it.

## Writing copy (UI, What's new, site, docs)
Writers are the audience, and they notice generated-sounding text.
- **Write like Office or Flare's own UI.** Use a plain verb phrase plus at most one ordinary sentence, in the second
  person, saying what happens for the user.
- **Avoid:**
  - colons joining clauses, arrows and semicolons
  - taglines
  - explaining how something works inside
- **Use Flare's vocabulary.**
  - Lint Topic and Lint Project find **issues**, shown in the House Style Issues pane.
  - The levels are Error, Warning and Suggestion.
  - The actions are Change, Change All and Ignore, never Accept or Reject.
  - Rules are disabled with **Disable Rule**.
- **For anything longer than a few strings,** show a copy deck before wiring it in.

## When the build fails against the real Flare DLL
The Flare docs are thin, so treat `docs/api-dump.txt` as authoritative. Fix it in `src/FlareAI.Flare/Plugin.cs`. The
details are in `src/FlareAI.Flare/CLAUDE.md`.
