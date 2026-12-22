# Contributing to Regard

Thanks for helping. This page covers building, testing and changing the code. For what Regard does, see the [README](README.md); for how the code is organised, [docs/development.md](docs/development.md).

## Set up

- Windows 10 (2004 or later) or Windows 11, x64.
- The .NET SDK from [global.json](global.json) (8.0.420 or a later 8.0.x feature band).
- For the window program (`Regard.App`): the Windows 10 SDK (10.0.19041 or later), e.g. Visual Studio 2022 with the ".NET desktop development" workload.
- PowerShell 5.1 or 7 for the scripts in `tools/`.

## Build and test

```powershell
pwsh tools/test-all.ps1 -Locked               # build the solution and run every test suite
pwsh tools/test-all.ps1 -Filter "FullyQualifiedName~Locali"   # only the localisation tests
pwsh tools/publish.ps1 -OutDir .\publish      # self-contained win-x64 build + smoke test of Regard.com
```

- `-Locked` restores in locked mode: the packages must match the committed `packages.lock.json` files. Changing a package means changing `Directory.Packages.props` and running `dotnet restore Regard.sln --force-evaluate`; commit the new lock files.
- Warnings are errors. The build must have 0 warnings.
- Build the solution without `-p:Platform=x64` (the app project sets x64 itself).
- On a network share keep `bin` and `obj` off it: `-ArtifactsPath "$env:TEMP\regard-art"`. If several builds run at the same time, give each its own folder.
- `dotnet publish -r win-x64` can rewrite the lock files; `tools/publish.ps1` restores them. Use the script for publishing.
- CI (`.github/workflows/ci.yml`) runs the same script on `windows-latest`, checks for vulnerable packages and does a publish smoke test. A pull request must be green.

## Test data

Tests, screenshots and bug reports use made-up data only. Tests work in temporary folders. Anything that starts the app or the CLI against a data folder you do not want to touch must set `REGARD_DATA_DIR` (or `--data-dir`) to a scratch folder; `--demo` uses a separate demo folder. Never commit a real database, backup or customer name. Demo data is clearly fictional: `example.com` / `example.org` addresses and phone numbers with `555`.

## Conventions

- **Core first.** All business logic lives in `Regard.Core` services, never in a view or view model and never in a CLI handler. Write the failing xUnit test first, then the code.
- **One function, two front ends (parity).** Every action a user can start in the window has a command-line equivalent. A window action gets an identifier in `src/Regard.App/Helpers/GuiActions.cs` and a row in [docs/parity.md](docs/parity.md); the tests check both directions and that every command in the table exists.
- **English code and docs.** Code, comments, commit messages, log lines, CLI help and documentation are in English.
- **Text a user sees goes into the resource files** (`src/Regard.App/Strings/{en-US,de-DE}/Resources.resw` for the window, `Regard.Localization` for Core and CLI messages), in English **and** German, never as a literal in code. The German UI uses the informal *du* form and the terms in [docs/development.md](docs/development.md#localisation). The localisation tests fail on missing keys, empty values, mismatched placeholders and German literals in code.
- **Stored values are language-neutral** (stable keys such as `call`, `meeting`; the label is looked up when it is shown). User-typed values are stored as typed.
- **Schema changes** append a new migration in `RegardDatabase`; an existing migration is never edited. Add a test that migrates a fixture of the old version (`tests/Regard.Core.Tests/Fixtures/`).
- **Nothing customer-specific**, in code, tests, docs or fixtures.
- `.editorconfig` has the formatting rules; nullable reference types are on.

## Dependencies

- Versions are pinned centrally in `Directory.Packages.props`. After a change, `dotnet list package --vulnerable --include-transitive` must be empty.
- A new package needs a licence that allows redistribution in an MIT program with an installer (MIT, Apache-2.0, BSD; no GPL/LGPL). Add it to [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Pull requests and releases

1. Branch from `main`, make the change, open a pull request. Keep it focused: say what changed, why, and how you tested it.
2. Use a [conventional](https://www.conventionalcommits.org) title such as `fix: keep the PATH entry after an update`; it becomes a line in the release notes.
3. CI must be green. Merges are squash merges.
4. **Every merged pull request is a release** (patch version, installed by the app on its own). A maintainer can add a label before merging: `release:minor` or `release:major` for a bigger version step, `release:critical` for an update that users cannot skip (security fixes). No version number to change, no tag to push. Details: [docs/development.md](docs/development.md#releases).

## License

Your contribution is released under the project licence in [LICENSE](LICENSE).
