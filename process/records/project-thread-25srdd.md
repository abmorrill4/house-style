Piece: W0.32
Kind: rework
Playbook: 1
Plan: none, small fix
Cases: 297a05f4
Case changed: tests/release/Release.Tests.ps1, a release no longer stops when main moves, and the script that stops it is now asked instead of copied
Case changed: tests/release/releases.test.mjs, the first look showed that the three copies of the rules let a withdrawn fault through, so the cases now ask the one script that has them
Compared: not needed
Look: 7d566cea, serious 2, other 8
Security look: not needed
Flare: none, it changes how a release is made and nothing that runs in Flare

## Look 1
By: a new agent
Tried: a stand-in GitHub that pages like the real one, with release.yml's own steps and releases.mjs run whole. Commits before a withdrawal, between it and its fix, the fix, and after. An open hold behind 100 newer closed ones. Dry runs. No status, another context's status, a pending one. Versions such as 0.3.100, 00.3.26 and one with a line break. A whole run started again, and only its failed jobs, after a newer release. withdraw twice, to a version withdrawn earlier, half done, and with more than 100 releases. release.ps1 whole with a stand-in gh and VM.
Broke on purpose: 34 pieces of release.yml and releases.mjs, of which 23 were caught, and 11 pieces of release.ps1, of which 10 were caught. What was not caught and mattered is below.
Not checked: a real run of release.yml, signing, GitHub's own behavior, the real VM, and Windows PowerShell 5.1 beyond GitHub's scripts job.
- serious: a commit merged after a withdrawal but before its fix could be released once the fix closed the hold, shown by: 0.3.25 withdrawn, a commit merged and checked, the fix merged, then release.ps1 -Rerun on the first commit
- serious: running the failed jobs of an old run again could publish older code over a newer release, shown by: a run for version 1.0.0 that failed, 0.3.26 released from a later commit, then the failed jobs run again
- other: withdraw could make a version that was withdrawn earlier the latest again, shown by: withdraw 0.3.26 --to 0.3.25 after 0.3.25 was withdrawn
- other: withdraw refused the version writers get now and didn't say which one to name, shown by: withdraw 0.3.25 after 0.3.26 was withdrawn
- other: only the newest 100 holds were read, shown by: one open hold older than 100 closed ones
- other: release.ps1 could name the wrong release at the end, shown by: a tag that appears during the tests
- other: a VM that refuses to run marked a commit that had passed as failed, shown by: a second -CheckOnly that ends with 201
- other: nothing failed when a dry run published, shown by: the line that ends a dry run removed
- other: four more pieces had no case that could fail, shown by: tags sorted as text, the last version check loosened, one page of holds, and withdraw not asking what the latest is
- other: tests/e2e/README.md and CLAUDE.md described the old steps, shown by: Release, step 7
