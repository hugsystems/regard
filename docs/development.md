# Development

How Regard is built, how the pieces fit together, and how a release is made. For setting up and the rules for pull requests, see [CONTRIBUTING.md](../CONTRIBUTING.md).

## Projects

| Path | What it is |
|---|---|
| `src/Regard.Core` | UI-free library: models, the SQLite store (WAL, FTS5, migrations), the search/filter engine, all services (contacts, history, notes, activities, attachments, statuses, saved searches, statistics), Excel export, backup and automatic backup, data quality and merge, per-person export, demo data. **All business logic is here.** |
| `src/Regard.Localization` | The English and German string tables for everything Core and the CLI say to a user, and the language selection (`--lang`, `REGARD_LANG`, setting, Windows language). |
| `src/Regard.Cli` | The command line: a small own parser, one command per file under `Commands/`, table and JSON output. Calls Core services only. |
| `src/Regard.Cli.Host` | `Regard.Console.exe`, copied as **`Regard.com`**: the console program a terminal starts for `regard` (a terminal prefers `.com` over `.exe` and waits for it, so pipes and redirection work). |
| `src/Regard.Updates` | Install hooks (PATH), the Velopack update client, the update policy and the `UpdateCoordinator` used by the window and by `regard update`. No UI. |
| `src/Regard.App` | The WinUI 3 window program `Regard.exe` (self-contained, unpackaged). Runs a command line when the first word is a command, before any WinUI starts. |
| `tests/*` | xUnit suites for each of the above (`Regard.App.Tests` links UI-free App files only). |
| `tools/` | `test-all.ps1` (build and test), `publish.ps1` (publish and smoke test), `pack-release.ps1` (Velopack packages, MSI, checksums), `local-release-test.ps1` (package, install, update and uninstall in a scratch folder). |
| `Scripts/` | `release_version.py` (the next version from the latest release and the PR labels) and `winget/make_manifest.py` (the winget manifest), each with its test. Run by the release workflow. |

Dependencies point one way: `App` and `Cli` use `Core`; `Core` knows nothing about either. `Cli.Host` only calls `CliEntry.Run`.

## Rules that keep it small

- **Core first.** A ViewModel or CLI handler only calls Core services. If Core lacks something, add it to Core with tests.
- **Parity.** Every window action has a command-line equivalent. `GuiActions.All` (a UI-free file) lists the actions; `docs/parity.md` has one row per action with its command. `ParityTests` (CLI) checks that every command in the table is valid and that every command is used by a row; the App tests check that the identifiers and the rows match.
- **Language-neutral storage.** History and activity types are stored as stable keys (`call`, `meeting`, `task`, `note`, `email`, `letter`, `visit`, `other`), JSON output uses keys and enums, built-in statuses carry a `builtin_key` so they can be shown in the current language until the user renames them. Only `message` fields in output are translated.
- **Migrations are append-only.** `RegardDatabase` holds a numbered list; an existing entry is never changed. Golden databases of old schema versions are in `tests/Regard.Core.Tests/Fixtures/` and are migrated in tests.
- **Data safety is tested:** the purge test looks for marker strings in the database bytes; restore tests use crafted ZIPs; the data-folder guard tests use typos.

## Localisation

- Window texts: `src/Regard.App/Strings/en-US/Resources.resw` (the primary file) and `de-DE`. XAML uses `x:Uid`; code uses `L10n.Get(key)`. Core and CLI texts: the tables in `Regard.Localization`.
- The tests check that both languages have the same keys, no value is empty, placeholders (`{0}`) match, and that no German literal is left in code outside the German tables.
- **German style:** informal *du*; short, plain sentences; no "Sie"/"Ihr". Established terms: *Kontakt*, *Verlauf* (history), *Termin* (appointment), *Aufgabe* (task), *Sicherung* (backup), *Papierkorb* (recycle bin), *endgültig löschen* (delete permanently), *Datenpflege* (data care). The public holidays are those of the German states; their names (and the names of the states) are translated like any other text. Stored words (history types, kinds, priorities) are keys; the German words of old databases live in exactly one place, `Data/LegacyValues.cs`, which is why the "no German literal" test exempts that file, the demo name lists (`DemoNames.cs`: proper names of fictional people and towns), the company legal forms (`ContactKeys.cs`) and the character table of the text folding (`TextFold.cs`).
- The language is chosen by the Windows display language; Settings can force English or German (restart needed). The choice is the key `Language` (`system`, `en`, `de`) in `ui-settings.json` of the data folder; `regard settings language` reads and writes the same value through `Regard.Core.UiSettingsFile`. For the command line the order is `--lang` > `REGARD_LANG` > that setting > Windows language > English. `--json` never depends on the language except for the `message`/`error` texts.
- **Stored values and display words.** `Labels` (Core) turns a stored key into the word of the current language (`Labels.HistoryType("call")` is "Call" or "Anruf") and parses what a person types (the key or the word of either language). `StatusLabels`/`Status.DisplayLabel` do the same for the five built-in statuses (`builtin_key`: `customer prospect supplier partner other`): the translated name is shown only while the stored label is still the original one.

## Updates and installation

Installation and updates use [Velopack](https://velopack.io).

- The pack id is **`Regard.App`**, so the program is installed to `%LOCALAPPDATA%\Regard.App` (`current\` holds the running version and is replaced on every update). It must never be `Regard`: `%LOCALAPPDATA%\Regard` is the default **data folder**, and the uninstaller deletes the whole install folder. A test (`ReleaseSetupTests`) guards this.
- Hooks (`Regard.Updates/InstallHooks`, wired in `Program.Main`): after install and after every update the `current` folder is added to the user `PATH` (so `regard` works in any terminal); before uninstall the PATH entry is removed. Velopack itself creates and removes the Start-menu shortcut. **The uninstaller never touches the data folder or backups.**
- `Program.Main` calls `VelopackApp...Run()` directly (`vpk pack` checks the IL of `Main` for it). Velopack's own auto-apply at start is off; the window start installs a downloaded update (`UpdateCoordinator.TryApplyPendingAtStart`), so a command-line call of `Regard.exe` never replaces files under a running script.
- **How the app updates itself** (the same flow as Mailgrove; the logic is `UpdatePolicy` and `UpdateCoordinator` in `Regard.Updates`, tested without any UI): Regard looks for a new version at start and then at most once a day while it runs (`updates.json` in the data folder keeps the choices). A found update is offered in a dialog with the release notes of every version in between: **Install** (downloads with a progress bar, then "Install and restart"; Velopack installs when Regard has closed), **Remind me later** (stays quiet for 24 hours) or **Skip this version** (a newer version asks again). A release whose notes carry `<!-- regard:critical -->` cannot be skipped. With **Install updates without asking** (Settings › Updates, `regard update settings --auto-install on`) the update is downloaded silently and installed the next time Regard starts; a critical release still asks. After an update the next start says so once. Settings › Updates shows the same state and has "Check for updates" (a manual check ignores "skip" and the reminder); `regard update check|apply|skip|remind|settings` do the same on the command line. A build from source or the portable ZIP is not installed by Velopack and reports "not supported". Runs with their own data folder (`REGARD_DATA_DIR`, tests) and `--capture` runs never check.
- The feed is the GitHub release list of `hugsystems/regard`. For local tests `REGARD_UPDATE_SOURCE` (a folder or URL with a Velopack feed) replaces it; `tools/local-release-test.ps1` uses that.
- Install-hook tests never touch your registry: `REGARD_TEST_REGISTRY_ROOT` names a `HKCU\Software\RegardTest_*` key that stands in for HKCU.

## Releases

**Every merged pull request on `main` is a release, and the app updates itself.** There is no version to raise and no tag to push.

1. **Merge a pull request into `main`.** `.github/workflows/release.yml` starts on every push to `main`. A first job (the gate) publishes only when the pushed commit is the merge commit of a merged pull request; a direct push does nothing. Only the merged commit is built, never the head of the pull request.
2. **The version is chosen by `Scripts/release_version.py`** (tested by `Scripts/test_release_version.py`): the first release is `1.0.0`, every later one is a patch bump of the latest release. The labels `release:minor` and `release:major` on the pull request bump more (major wins). The label `release:critical` does not change the number: it puts `<!-- regard:critical -->` at the top of the release notes, so the app does not let users skip that update.
3. **The first release is started by hand:** Actions › Release › Run workflow, version `1.0.0`. A manual run always publishes; a requested version must be higher than the latest release.
4. The release job checks that the merged commit is on `main`, refuses to publish older code as newer on a rerun, refuses an existing release, draft or tag, writes the release notes (the first release says "First public release."; later ones are GitHub's generated notes between the two tags), runs `Scripts/test_release_version.py` and `tools/test-all.ps1 -Locked` (warnings are errors), publishes with `tools/publish.ps1 -Version <version>` and smoke-tests the result. `<Version>` in `Directory.Build.props` is only the default for local builds (`1.0.0`); the release never compares it with anything.
5. **Packing** is `tools/pack-release.ps1`, the same script `tools/local-release-test.ps1` runs: earlier packages are fetched with `vpk download github` (for delta packages), then `vpk pack` makes the installer `Regard-Setup.exe`, the MSI `Regard-Setup.msi` (per user or per machine), `Regard-Portable.zip`, the full and the delta package and the update feed. If a file was renamed only in case between two versions (Velopack's delta patch compares names case-sensitively), that version is packed without a delta. `SHA256SUMS.txt` covers everything a person downloads. The release is created as a **draft**, only this version's packages, the feed and the installers are uploaded, the asset list is checked, and then it is published as the latest release.
6. **Signing** is optional: with the secrets `SIGNPATH_API_TOKEN` and `SIGNPATH_ORGANIZATION_ID` (and the variables `SIGNPATH_PROJECT_SLUG`, `SIGNPATH_POLICY_SLUG`, default `regard` and `release-signing`) the published files are signed by SignPath before packing. Without them the release goes out unsigned and the README explains the SmartScreen warning.
7. **winget:** after a release the `winget` job writes the manifest (`Scripts/winget/make_manifest.py`, package `HugSystems.Regard`, installer `Regard-Setup.exe`, per user) and attaches it to the run as the artifact `winget-manifest`. With the secret `WINGET_PAT` it also opens the pull request to `microsoft/winget-pkgs`.

No secret is required for a release (the built-in `GITHUB_TOKEN` is enough); `WINGET_PAT` and the SignPath settings are optional. `VPK_VERSION` in the workflow must equal the Velopack package version in `Directory.Packages.props` (a test checks it), and every action in the workflows is pinned by commit SHA.

**How the app finds an update:** the packages are on the GitHub releases; the app reads the feed of `hugsystems/regard` (`releases.win.json` of the releases), compares versions and downloads the delta or full package (see "Updates and installation" above).

**Try the pipeline locally:** `pwsh tools/local-release-test.ps1` publishes `1.0.0` and `1.0.1`, packs both into a local feed with the same `tools/pack-release.ps1`, and checks the files (installer, MSI, portable ZIP, delta package, checksums). With `-Install` it also installs into a scratch folder, checks `regard --version` through the PATH entry, finds and applies the update from the local feed, uninstalls and verifies that everything except the data is gone. Read the header of the script for exactly what `-Install` touches (it is not meant for a PC that already has Regard installed). Validate the workflows with `actionlint` and the scripts with `python -B Scripts/test_release_version.py` and `python -B Scripts/winget/test_make_manifest.py`.

## The public repository

The public repository starts from a clean export of the maintainers' working copy with one commit ("Regard 1.0.0"): a whitelist of folders and files is copied (working notes, review reports and design drafts stay out), a scan checks every file name and every text file for paths, host names, personal or customer data and email addresses other than `@example.org` / `@example.com`, and the exported tree is built and tested on its own with the locked package versions. The scan belongs to the export step and is not part of the public repository, so the public CI has no leak scan; it runs the tests, the vulnerable-package check and the publish smoke test. The history of the working copy is not published. If you fork Regard you can ignore all of this; it only explains why the first commit looks the way it does.

## Useful environment variables and switches

| Name | Effect |
|---|---|
| `REGARD_DATA_DIR` / `--data-dir <dir>` | Data folder (must already contain `regard.db`, unless `--create`) |
| `--demo`, `--demo-reset` | Use / regenerate the demo data (separate folder, fictional data) |
| `REGARD_LANG` / `--lang en\|de` | Language of CLI output (`--lang` beats `REGARD_LANG`, which beats the setting in `ui-settings.json`) |
| `REGARD_UPDATE_SOURCE` | A local update feed (folder or URL) for tests |
| `REGARD_TEST_REGISTRY_ROOT` | Registry key the install hooks write to in test runs |
| `REGARD_CLI_DEBUG=1` | Full exception text on CLI errors |
