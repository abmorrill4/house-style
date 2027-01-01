# Release details

The steps are in SKILL.md.

## Releases
- **Releases run only when the owner asks.** Start one with `powershell.exe -NoProfile -File scripts\release.ps1` from a clean, current `main`. It prints what will ship, runs every live test on the VM and starts `release.yml` only if they all pass. `-CheckOnly` runs the same check without releasing. Never start `release.yml` directly.
- **One kept Flare.** Live tests share one Flare (`tests/e2e/README.md`). Until three full checks of three commits, AI tests included,
  match a run with a Flare per test with every test passing in both, `release.ps1` runs both, the per-test run decides, and a check takes nearly twice as long.
- **What is waiting.** `release.ps1 -Status` lists the changes since the last release, draft advisories and anything blocking, without the VM.
- **A failed check** names every failed test. A test gets one rerun per commit (`-Rerun` runs only what has not passed). Two failures block the release until a new commit. A test that passed only on its rerun is flaky: file it with the printed `gh issue create` command and find why. Details are in `tests/e2e/README.md`.
- **The VM health check** (`tests\e2e\vm.ps1 health`) runs daily from the `HouseStyleVmHealth` task on the owner's PC and tells the owner through Den Den. After a Flare renewal, update `G:\HouseStyle\vm\health.json`.
- **The commit that was tested is the one that ships,** wherever `main` has gone since. `release.ps1` puts the result on the commit as its `live-tests` status, and
  `release.yml` refuses a commit that isn't on `main`, that CI or the live tests haven't passed, or that is held. Only a changed workflow on `main` means testing again. `releases.mjs check` has every rule, and `release.ps1` and
  `release.yml` both ask it, `release.yml` again right before it publishes.
- **Holding releases.** `node scripts/release/releases.mjs hold --why "..."` opens an issue labeled `hold-releases`, from any session that may open issues. Nothing goes
  out while one is open, a release that is being made included. Run `lift` only on the owner's word. The reason is public.
  Never put the label on an issue that somebody else opened, because they can close it.
- **A bad release,** on the owner's word: `node scripts/release/releases.mjs withdraw 1.0.1 --to 1.0.0 --why "..."`. New downloads and update checks get the older version
  again, and releases are held by an issue. A copy that already has the bad version needs a fix with a higher number. Put "Fixes #" and the issue's number in the pull
  request that fixes it, which lifts the hold. From then on only `main` as it was when the issue closed, or newer, can be released, because anything older has the fault too. If `main` has the
  fix already, close the issue.
- **The same without a session.** On GitHub, open the page of the last good release, select Edit, tick **Set as the latest release** and save. Then open an issue with the
  label `hold-releases` and the title "House Style 1.0.1 is withdrawn". A cloud session can do only the issue, and `withdraw` says so.
- **Options.** `release.ps1 -Version x.y.z` picks the version (default is the next patch). `-DryRun` makes a draft release and deletes it.
  Watch with `gh run watch <id> --exit-status`, retry with `gh run rerun <id> --failed`, then publish any advisories it fixes.
- **What it does.** It signs the `FlareAI.*` DLLs and EXEs and `Install.ps1` with Azure Artifact Signing, builds
  `HouseStyle-<ver>.zip` and `HouseStyle-Setup.exe` (signed), signs `checksums.txt` with the RSA key, verifies and publishes. Publishing creates the tag, so a failed run burns no version. Never push a tag yourself.
- **Signing needs** the `release` environment's secrets (`AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_CLIENT_ID`,
  `SIGNING_ACCOUNT`, `UPDATE_SIGNING_KEY`) and variables (`SIGNING_ENDPOINT`, `SIGNING_PROFILE`). The signing identity
  expires 2027-11-06. Renew it before then, or releases stop. The Azure federated credential trusts only
  `environment:release` of this repo.
- **The signing key backup is on the owner's machine,** DPAPI-encrypted at
  `%APPDATA%\HouseStyle-release\update-signing-key.dpapi`. Never print it, copy it or commit it.

