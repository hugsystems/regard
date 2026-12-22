# Privacy

Regard is a local program. This page says exactly what it stores, where, what leaves your PC, and what you can do about it.

## What is stored, and where

| What | Where | Notes |
|---|---|---|
| Contacts, phone numbers, email addresses, addresses, contact persons, tags, notes, history, appointments, tasks, statuses, saved searches | `regard.db` (SQLite) in the data folder | |
| Attachments | `attachments\` in the data folder, under generated names | The original file name is kept in the database |
| Settings of the window (language, first-start hint), of the automatic backup (target folder, interval, last result) and of the update check | `ui-settings.json`, `settings.json`, `updates.json` in the data folder | No contact data. They are not part of a backup and a restore leaves them as they are |
| Logs | `logs\` in the data folder | Errors of the program; no contact data by design. Look at a log before you send it to anyone |
| Backups | The folder you choose (default `Documents\Regard Backups`), as ZIP files | A full copy of the database and the attachments. **Not encrypted** |
| The program | `%LOCALAPPDATA%\Regard.App` (installer) | No data in there; removing it never touches your data |

The data folder is `%LOCALAPPDATA%\Regard` unless you set `REGARD_DATA_DIR` or start with `--data-dir`. Demo mode uses `%LOCALAPPDATA%\Regard\Demo` with invented data.

## What leaves your PC

- **Nothing about your contacts, ever, by Regard itself.** There is no account, no server, no analytics and no crash reporting.
- **The update check.** At most once a day (and when you press "Check for updates") Regard asks `github.com/hugsystems/regard` for the list of releases, the same way a browser would. GitHub sees your IP address and the program name and version; no data from your database is sent. You can turn the check off in Settings. A new version is only downloaded from that release page.
- **Things you start yourself.** "Write an email" opens your mail program with the address filled in (Regard sends no mail). Opening an attachment starts the program Windows associates with it. Exports and backups go where you put them.

## Your rights regarding the people in your data

If you hold personal data of other people (customers, suppliers, prospects) you are the controller under data-protection law (for example the GDPR). Regard helps:

- **Access and portability:** *Export data of this person* (window) or `regard contact export <id> --out person.zip` writes everything about one contact (`contact.json` with all fields, notes, history, appointments) plus their attachments.
- **Erasure:** *Delete permanently* removes the contact and its attachments from the database and overwrites the freed space (see [SECURITY.md](../SECURITY.md)). Backups made earlier still contain the contact until they are rotated out; delete old backup files by hand if it must disappear everywhere.
- **Data care:** the *Data care* page finds incomplete records and duplicates, so wrong data can be corrected or merged.

## Protecting the data

- Encrypt the drive that holds the data folder and, more importantly, the backup target (BitLocker or another encrypted volume). Regard does not encrypt files itself.
- Keep the backup target off the same physical disk and out of cloud-synchronised folders unless that disk or service is encrypted and trusted.
- Give each Windows user their own account; the data folder is in that user's profile.

## Uninstalling

Removing Regard (Settings > Apps) deletes the program, the Start-menu entry and the `PATH` entry. It **keeps** the data folder and the backups. To remove everything, delete `%LOCALAPPDATA%\Regard` and your backup folder yourself afterwards.
