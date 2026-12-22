# Security

## Reporting a vulnerability

Please report security problems privately, not in a public issue. Use GitHub's [private vulnerability reporting](https://github.com/hugsystems/regard/security/advisories/new) for this repository.

Include what you found, the version (Settings > About, or `regard --version`) and how to reproduce it. Do not attach a real database, backup or screenshots with real contacts; a small made-up example (try `regard --demo`) is enough.

You will get an answer within a few days. Fixes ship as a normal release; the update installs the next time Regard starts.

## Supported versions

Only the latest release gets fixes. Regard updates itself, so that is the version most people run.

## Scope

In scope: the Regard program (`Regard.exe`, `Regard.com`), its installer and update mechanism, and the data it writes.

Examples of what we want to hear about: opening an attachment or a backup can run code or write outside Regard's folders; a crafted backup ZIP or database damages data that is not Regard's; a command-line argument is interpreted as something else; an update can be redirected to a file that is not ours; data leaves the PC without you asking.

Out of scope: problems that need an attacker who already has your Windows account or administrator rights (such a person can read your data folder directly), the code-signing state of the binaries (they are unsigned today, see the README), and findings in third-party components that are already fixed in a newer version of that component (tell us and we update it).

## What Regard does with your data

- **Local only.** Contacts, history, notes and attachments stay in the data folder on your PC (`%LOCALAPPDATA%\Regard` unless you chose another one). Regard has no server and sends no telemetry.
- **The only connection** it makes on its own is the update check to `github.com/hugsystems/regard`, at most once a day. It sends no data from your database. You can switch it off in Settings.
- **Unencrypted.** The database, the attachments and the backups are ordinary files without encryption. Regard relies on Windows for that: use BitLocker (or another encrypted volume) for the drive with your data and, above all, for the backup target. Regard warns when a backup target is on the same disk as the data, or in a folder that a cloud service synchronises; a cloud copy of an unencrypted backup is a copy of your contacts on someone else's server.
- **Backups.** A backup is a ZIP with `regard.db` and the attachments. Restoring accepts only what Regard writes itself (no other file names, no path tricks, size limits) and never deletes a folder that is not a Regard data folder; the state before a restore is kept for 30 days.
- **Attachments** are copied into `attachments\` under a generated name. Regard opens them with the program Windows associates with the file type. Files that can run code (scripts, installers, shortcuts, macro documents and similar) are flagged, and you are asked first. Treat attachments like any download.
- **Purge (delete permanently).** Moving a contact to the recycle bin hides it; *Delete permanently* (or *Empty recycle bin*) removes the rows, overwrites the freed space in the database (`secure_delete`), rebuilds the search index entries and compacts the file (`VACUUM`), and removes its attachment files. **Backups made before the purge still contain the contact** until the rotation (default: the newest ten) has replaced them. If a contact has to disappear everywhere, delete the old backup files by hand as well. The data export per person (`regard contact export`) and the purge together cover access and erasure requests under data-protection law; Regard is a tool, the responsibility for how you use it stays with you.
- **Updates** come from the GitHub release of this repository. Velopack checks the file hashes listed in the release feed; the packages are not signed yet. Every release lists the SHA-256 sums in `SHA256SUMS.txt`.

## Safe by default

`--data-dir` and `REGARD_DATA_DIR` must point to an existing Regard data folder (or you pass `--create`), so a typo never silently starts an empty database; destructive commands need `--yes`; the installer runs per user and needs no administrator rights.
