# Release details

Moved from the root CLAUDE.md, word for word. The steps are in SKILL.md.

## Releases
- **Releases run only when the owner asks.** Start one with `powershell.exe -NoProfile -File scripts\release.ps1` from a clean, current `main`. It prints what will ship, runs every live test on the VM and starts `release.yml` only if they all pass. `-CheckOnly` runs the same check without releasing. Never start `release.yml` directly.
- **One kept Flare.** Live tests share one Flare (`tests/e2e/README.md`). Until three full checks of three commits, AI tests included,
  match a run with a Flare per test with every test passing in both, `release.ps1` runs both, the per-test run decides, and a check takes nearly twice as long.
- **What is waiting.** `release.ps1 -Status` lists the changes since the last release, draft advisories and anything blocking, without the VM.
- **A failed check** names every failed test. A test gets one rerun per commit (`-Rerun` runs only what has not passed). Two failures block the release until a new commit. A test that passed only on its rerun is flaky: file it with the printed `gh issue create` command and find why. Details are in `tests/e2e/README.md`.
- **The VM health check** (`tests\e2e\vm.ps1 health`) runs daily from the `HouseStyleVmHealth` task on the owner's PC and tells the owner through Den Den. After a Flare renewal, update `G:\HouseStyle\vm\health.json`.
- **Options.** `-f version=x.y.z` picks the version (default is the next patch). `-f dry_run=true` makes a draft release and deletes it.
  Watch with `gh run watch <id> --exit-status`, retry with `gh run rerun <id> --failed`, then publish any advisories it fixes.
- **What it does.** It signs the `FlareAI.*` DLLs and EXEs and `Install.ps1` with Azure Artifact Signing, builds
  `HouseStyle-<ver>.zip` and `HouseStyle-Setup.exe` (signed), signs `checksums.txt` with the RSA key, verifies and publishes. Publishing creates the tag, so a failed run burns no version. Never push a tag yourself.
- **Signing needs** the `release` environment's secrets (`AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `AZURE_CLIENT_ID`,
  `SIGNING_ACCOUNT`, `UPDATE_SIGNING_KEY`) and variables (`SIGNING_ENDPOINT`, `SIGNING_PROFILE`). The signing identity
  expires 2027-11-06. Renew it before then, or releases stop. The Azure federated credential trusts only
  `environment:release` of this repo.
- **The signing key backup is on the owner's machine,** DPAPI-encrypted at
  `%APPDATA%\HouseStyle-release\update-signing-key.dpapi`. Never print it, copy it or commit it.

