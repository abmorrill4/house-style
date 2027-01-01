---
name: release-house-style
description: Use only after Arthur has said yes, in his own message, to a named House Style version. Covers 1.0.0 and an urgent 0.3 fix, on his PC.
---
# Release House Style
Read `process/playbook.md` first. Without his message naming the version, stop. Options, signing and failed checks are in `reference.md` beside this file.

**1.0.0** goes out when every group is finished and the finishing list in the plan is done. The user guide, pictures and clips are made once, before it.
**An urgent 0.3 release** is only for lost or damaged text, House Style or Flare not working, or security. When `main` holds nothing
unreleased but the fix, go straight to step 2. When the newest release is the one at fault, ask him about taking it back first ("A bad release" in `reference.md`).

1. **Urgent, with unreleased work on `main`:** one pull request puts `src`, `styleguide`, `tools`, `tests`, `corpus`, `ref`, `installer`, `Directory.Build.props` and `changes` back to the last
   release's files, with `git restore --source=<the last tag> --staged --worktree -- <those folders>`, which also takes out files that are new
   since. Check with `git diff --stat <the last tag> -- <those folders>` that nothing is left. Then add the fix. `.github`, `scripts`, `process` and `.claude` stay as they are. It adds
   `Frozen <date>` to `process/log.md`, and from then on `hs.py merge` lets nothing else in until step 4. Its record says `Kind: release` with his
   words, and has failing cases and a `Fault:` line like any fix. The tool leaves out each file that is as it was in the last release, and judges the
   rest. Its live tests pass on that branch before it merges. This has only been tried on a copy, so look at every file in it. A second urgent fix while `main` is frozen is
   a plain `Kind: release` pull request with no `Frozen` line.
2. **`powershell.exe -NoProfile -File scripts\release.ps1 -NoAi`** on the PC, from a clean `main`. It runs every live test but the `ai-` ones, and starts the signed release
   only if they all pass. `-NoAi` stays until the log says that Arthur allowed paid AI. It also drops the `ai-` tests that need none, so run those
   first, on the same commit: `tests/e2e/README.md` has the command under "No paid AI". One that fails stops the release. Wait for it to end. Don't start `release.yml` yourself, and never make a tag.
3. **If a live test fails,** it's a fault. The script allows one more try on that commit, with `-Rerun`. After a second failure, a new commit is needed.
4. **Urgent, with step 1:** a second pull request, also `Kind: release` with his words, brings the other work back. `python3 process/hs.py
   open-again` merges it with the urgent fixes, prints the one command that puts the result in place, and names each file where both changed the
   same lines, which you put together by hand and name in the brief of the agent that looks. Add `Open again <date>` to the log. The tool works out the same result and refuses any other. Then merging starts again.
5. **Look at the release page** and at What's new, and publish any advisory it fixes. Report the version, the commit, the test count, and which `ai-` tests didn't run.
