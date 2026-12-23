# SessionStart hook: a few lines of orientation for a new chat in this repo (stdout goes into Claude's context).
# Fast and offline: no fetch, no network. Never fails the session.
$ErrorActionPreference = "SilentlyContinue"
$top = (git rev-parse --show-toplevel 2>$null)
if (-not $top) { exit 0 }
$common = (git rev-parse --path-format=absolute --git-common-dir 2>$null)
$main = if ($common) { Split-Path $common -Parent } else { $top }
$branch = (git branch --show-current 2>$null)
$behind = (git rev-list --count "HEAD..origin/main" 2>$null)
$dirty = @(git status --porcelain 2>$null).Count

$lines = @("House Style session: $top on '$branch'" + $(if ($behind -and $behind -ne "0") { ", $behind commit(s) behind origin/main (as of the last fetch)" } else { "" }) + $(if ($dirty) { ", $dirty uncommitted change(s)" } else { "" }) + ".")
if ((Resolve-Path $top).Path -eq (Resolve-Path $main).Path) {
    $lines += "This is the main checkout: do task work here on a short branch from origin/main. Use a worktree only when another session is working in parallel (see CLAUDE.md)."
}
$state = "G:\Obsidian\Log Pose\_System\state.ps1"   # digest of planning cards: what is in Building, what was updated last, what changed since last session
if (Test-Path $state) {
    $digest = @(& $state 2>$null) -join "`n"
    if ($digest) { $lines += $digest }
}
$lines -join "`n"
exit 0
