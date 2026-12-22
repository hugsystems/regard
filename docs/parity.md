# GUI / CLI parity

Every GUI action has a CLI command (`regard <command>`, i.e. `Regard.com`, or `Regard.exe <command>`). Rows are appended, never reordered.
`ParityTests` (tests/Regard.Cli.Tests) parses the second column: every command written in backticks must be recognized by the CLI parser, and every CLI command must be used by a row.
Format: `| GUI action | CLI command |`, command in backticks, placeholders in `<angle brackets>`.
A row for a GUI action that has an identifier in `GuiActions.All` (src/Regard.App/Helpers/GuiActions.cs) starts with that identifier in backticks, e.g. `` `contacts.new` New contact ``; the App tests check both directions (every identifier has a row, every identifier in the table exists).

## Contacts (P-A)

| GUI action | CLI command |
|---|---|
| `contacts.list` Show and sort the contact list | `contact list --sort name` |
| `contacts.search` Quick search | `contact search --text kessler` |
| `contacts.filter` Targeted search (field + operator + value) | `contact list --where zip^=777` |
| Status filter (chips) | `contact list --status CUS` |
| `contacts.show` Contact details (overview) | `contact show 1` |
| `contacts.new` New contact | `contact add --last-name Muster` |
| `contacts.edit` Edit a contact | `contact edit 1 --city Freiburg` |
| `contacts.delete` Delete a contact (recycle bin) | `contact delete 1 --yes` |
| Show the recycle bin | `contact deleted` |
| `contacts.restore` Restore a contact | `contact restore 1` |
| Add a phone number | `phone add 1 --number 0000-111` |
| Remove a phone number | `phone remove 1 --index 1` |
| Add an email address | `email add 1 --address a@example.com` |
| Remove an email address | `email remove 1 --index 1` |
| Add an address | `address add 1 --city Freiburg` |
| Remove an address | `address remove 1 --index 1` |
| Add another contact person | `person add 1 --name Example` |
| Remove a contact person | `person remove 1 --index 1` |
| Add a tag | `tag add 1 --name CNC` |
| Remove a tag | `tag remove 1 --name CNC` |
| Show the tags | `tag list` |
| Show the saved searches | `search saved list` |
| Save a search | `search saved save --name Test --text kessler` |
| Load a saved search | `search saved run 1` |
| Delete a saved search | `search saved delete 1 --yes` |
| `contacts.export-xlsx` Export to Excel | `export xlsx --out list.xlsx` |
| Show the notes (Notes tab) | `note list 1` |
| `notes.add` Add a note | `note add 1 --text Hello` |
| `notes.edit` Edit a note | `note edit 1 --text New` |
| `notes.delete` Delete a note | `note delete 1 --yes` |
| `settings.backup-create` Settings: create a backup | `backup create --out backup.zip` |
| `settings.backup-restore` Settings: restore a backup | `backup restore --from backup.zip` |
| Settings: show the data folder | `stats` |
| Export: column selection (dialog with check boxes) | `export xlsx --out list.xlsx --columns company,name,zip,city` |
| Add a filter (flyout: field, condition, value), condition "is empty" | `contact list --where phone?` |
| Combine filters (status AND ZIP AND tag) | `contact list --status CUS --where zip^=777 --where tag==CNC` |
| Reverse the sort order by clicking a column header | `contact list --sort city --desc` |
| Contact editor: choose a status | `status list` |
| Contact editor: choose a tag | `tag list` |
| `contacts.purge` Recycle bin: delete a contact permanently (confirmation dialog) | `contact purge 1 --yes` |
| `contacts.purge-all` Empty the recycle bin (confirmation dialog) | `contact purge --all --yes` |

## Appointments, history, attachments (P-B)

| GUI action | CLI command |
|---|---|
| `calendar.show` Show the calendar by day, week or month | `calendar --from 2026-01-01 --to 2026-01-31` |
| `tasks.show` Task list (overdue, today, 7 days) | `tasks --bucket overdue` |
| Show an appointment or task | `activity show 1` |
| Appointments of a contact (Appointments tab) | `activity list --contact 1` |
| `activities.new` New appointment or task | `activity add --subject Test --start 2026-01-05T10:00` |
| `activities.edit` Edit an appointment | `activity edit 1 --subject New` |
| `activities.complete` Complete an appointment (result text goes to the history) | `activity complete 1 --result Done` |
| `activities.delete` Delete an appointment | `activity delete 1 --yes` |
| Show the history, filter by type | `history list 1 --type call` |
| `history.add` Add a history entry | `history add 1 --type note --subject Test` |
| Edit a history entry | `history edit 1 --subject New` |
| Delete a history entry | `history delete 1 --yes` |
| `attachments.add` Add an attachment | `attach add --activity 1 --file file.txt` |
| Show the attachments (Files tab) | `attach list --contact 1` |
| `attachments.open` Open an attachment (programs and scripts: warning, "Open anyway") | `attach open 1 --yes` |
| Files: show in folder (also the default of the warning for programs) | `attach reveal 1` |
| Creating a backup first cleans up orphaned attachment files automatically | `attach cleanup --yes` |
| Remove an attachment | `attach remove 1 --yes` |
| All open tasks (Tasks page) | `tasks` |
| Calendar: the appointments of one day (day view) | `calendar --from 2026-01-05 --to 2026-01-05` |
| Go to the contact (appointment context menu) | `contact show 1` |
| Appointment: remove an attachment from the dialog | `attach remove 1 --yes` |

## Miscellaneous (P-C)

| GUI action | CLI command |
|---|---|
| Show the status list (filter chips, combo box) | `status list` |
| Settings, manage statuses: list with the number of contacts | `status list` |
| Settings, manage statuses: add a status | `status add --code TST --label Test` |
| Settings, manage statuses: change the name or colour | `status edit TST --label New --color #00838F` |
| Settings, manage statuses: delete a status (only when no contact uses it) | `status delete TST --yes` |
| Statistics (counters) | `stats` |
| Regenerate the demo data (`--demo-reset`) | `demo reset --yes` |
| Help | `help` |
| Version | `--version` |

## Data quality, privacy, backup (W4)

| GUI action | CLI command |
|---|---|
| Data quality: report with a score 0-100 and suggestions per kind | `check` |
| Data quality: show only one kind of issue | `check --kind missingEmail --limit 0` |
| Data quality: show possible duplicates | `duplicates list` |
| Data quality: merge contacts (dialog with a preview per field) | `contact merge 1 2 --take company=2 --yes` |
| Contact: "Export this person's data" (access request, portability) | `contact export 1 --out request.zip` |
| Settings: delete earlier states of the data after a restore | `backup cleanup --dry-run` |
| Settings: backup with retention (keep the last N) | `backup create --out backups\ --keep 14` |
| Create a contact only if it does not exist yet (import scripts) | `contact add --company Example --zip 79100 --if-not-exists` |
| Data quality: remember a group as "not duplicates" ("Ignore group") | `duplicates ignore 1 2` |
| Data quality: undo ignoring a group | `duplicates unignore 1 2` |
| Settings, automatic backup: state for the info bar and monitoring (due, needs attention; exit 4) | `backup auto status` |

## Everyday use, data quality page (W5)

Rows that start with an identifier in backticks belong to `GuiActions.All` (`GuiParityTests` checks both directions).

| GUI action | CLI command |
|---|---|
| `contacts.quick-call` Note a call (button, context menu, Ctrl+Shift+A) | `history add 1 --type call --subject "Call back agreed"` |
| `contacts.quick-appointment` Plan an appointment (button, context menu, Ctrl+Shift+T) | `activity add --subject Offer --start 2026-01-05T10:00 --contact 1` |
| `contacts.quick-note` Note (button, context menu) | `note add 1 --text Hello` |
| `contacts.person-export` Export this person's data (overview) | `contact export 1 --out request.zip` |
| `contacts.status-new` Contact editor: "New status …" creates a status and selects it | `status add --code NEW --label New --color #00838F` |
| `settings.backup-now` Settings: "Back up now" (straight to the target folder of the automatic backup, with rotation) | `backup auto run --force` |
| `quality.show` Data quality: score 0-100 and suggestions per kind | `check` |
| `quality.duplicates` Data quality: duplicate contacts | `duplicates list` |
| `quality.merge` Data quality: "Merge…" (preview per field, choice by radio button) | `contact merge 1 2 --take company=2 --yes` |
| `quality.open-contact` Data quality: "Open" jumps to the contact | `contact show 1` |

## Automatic backup, data quality polish, calendar (W5b)

| GUI action | CLI command |
|---|---|
| `settings.autobackup-toggle` Settings, automatic backup: switch on and off (default: on, no questions asked) | `backup auto --disable` |
| Settings, automatic backup: switch on again | `backup auto --enable` |
| `settings.autobackup-target` Settings, automatic backup: target folder "Change…" | `backup auto --target backups` |
| `settings.autobackup-keep` Settings, automatic backup: number of backups to keep (1-100, default 10) | `backup auto --keep 10` |
| Settings, automatic backup: interval in hours (default 24) | `backup auto --interval-hours 24` |
| `settings.autobackup-open-folder` Settings, automatic backup: show target folder, last backup and result, "Open folder" | `backup auto` |
| Background run of the app (a minute after the start, then hourly, and on exit): backs up when due | `backup auto run` |
| `settings.holiday-region` Settings, calendar: state for the public holidays (default BW) | `settings holidays --region BW` |
| Settings, calendar: all states | `settings holidays --list` |
| `quality.ignore` Data quality: "Ignore" on a suggestion (per contact and kind) | `check ignore 1 MissingEmail` |
| `quality.unignore` Data quality: "Show again" / "Undo" | `check unignore 1 MissingEmail` |
| `quality.show-ignored` Data quality: "Show ignored" | `check --include-ignored` |

## W5c-B (restore from the list, ignore a group)

| GUI action | CLI command |
|---|---|
| `settings.backup-restore-listed` Settings, automatic backup: "Restore…" on one of the listed backups (asks first, the current state stays as a copy for 30 days, Regard restarts) | `backup restore --from backup.zip --overwrite --yes` |
| `quality.duplicates-ignore` Data quality, duplicate contacts: "Ignore group" / "Show again" | `duplicates ignore 1 2` |

## Email and language (W7-B)

| GUI action | CLI command |
|---|---|
| `contacts.mail` Contact: "Write email" (header, address in the overview, context menu, Ctrl+Shift+M) opens the default mail program with `mailto:` | `contact mail 1 --print` |
| `settings.language` Settings: language of the window (System / English / Deutsch, applies after a restart) | `settings language de` |

## Updates (W7-C, W9)

| GUI action | CLI command |
|---|---|
| `update.check` Settings, Updates: "Check for updates" | `update check` |
| `update.install` Settings, Updates: "Download update" / "Restart to update"; the dialog's "Install" | `update apply` |
| `update.skip` Update dialog: "Skip this version" (not for a critical update) | `update skip` |
| `update.remind` Update dialog: "Remind me later" (24 hours) | `update remind` |
| `settings.update-auto-check` Settings, Updates: "Check for updates automatically" (at most once a day) | `update settings --auto-check off` |
| `settings.update-auto-install` Settings, Updates: "Install updates automatically" (off: Regard asks first) | `update settings --auto-install on` |

## Labels and required fields (W8)

| GUI action | CLI command |
|---|---|
| Settings, Labels: show the lists (phone, email, address; default, hidden, number of uses) | `labels list` |
| `settings.labels-add` Settings, Labels: "Add label" | `labels add phone "Home office"` |
| `settings.labels-rename` Settings, Labels: change the name (built-in labels too) | `labels rename phone mobile Cell` |
| `settings.labels-move` Settings, Labels: move up / down | `labels move phone fax --to 1` |
| `settings.labels-hide` Settings, Labels: "Hide" | `labels hide phone fax` |
| `settings.labels-unhide` Settings, Labels: "Show" a hidden label again | `labels unhide phone fax` |
| `settings.labels-delete` Settings, Labels: delete a custom label (only when nothing uses it, otherwise hide it) | `labels delete address Depot --yes` |
| `settings.labels-default` Settings, Labels: the default of each list | `labels default email private` |
| `contacts.label-new` Contact editor: "New label …" in the drop-down creates a label and selects it | `labels add email Newsletter` |
| Contact editor: a new row starts with the default label; a single filled field is enough to save | `contact add --email a@example.org --phone "0711 5551234" --phone-label mobile` |
