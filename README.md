<p align="center">
  <img src="docs/branding/regard-256.png" width="128" alt="">
</p>

<h3 align="center">Regard</h3>

<p align="center">
  A simple contact manager for Windows that keeps your customers, calls and appointments in one place.
</p>

<p align="center">
  <img src="docs/img/contacts.png" width="720" alt="">
</p>

## Install

Download the latest version from [Releases](https://github.com/hugsystems/regard/releases/latest) and run it. Regard updates itself.

Requires Windows 10 22H2 or Windows 11. The app is not code-signed yet, so Windows may show a SmartScreen warning.

## How It Works

1. Add your contacts: companies, people, phone numbers, email and addresses.
2. Log calls, plan appointments and add notes. Regard keeps the history of every contact.
3. Find anyone by name, ZIP code or status, and export lists to Excel.

Your data stays on your PC in a single folder. Regard backs it up every day, keeps the last ten backups and restores any of them in Settings. Backups are not encrypted, so keep them on an encrypted drive.

Deleted contacts go to the recycle bin first. Data quality shows missing details and possible duplicates, and merges duplicates for you.

Regard is available in English and German. Try it with sample data: `regard --demo`.

## Command Line

```sh
regard stats                    # Show what is in Regard
regard contact search kessler   # Find contacts
regard backup auto run          # Back up now
regard help                     # List all commands
```

## Build

```sh
dotnet build Regard.sln
pwsh tools/test-all.ps1
```

## License

MIT, see [LICENSE](LICENSE).
