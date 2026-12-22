# Regard command line

Every GUI function is also a command. The GUI and the command line call the same services in `Regard.Core`; there is no business logic in the CLI handlers. The table `GUI action -> command` is [parity.md](parity.md); `tests/Regard.Cli.Tests` checks that every row of it is a valid command and that every command has a row.

## Programs

| Program | Use |
|---|---|
| `Regard.exe <command>` | The app itself. When the first word is a command, it runs before WinUI starts, opens no window and attaches to the console of the parent (cmd, PowerShell). Without arguments or with `--demo`, `--page ...` it starts the window as before. |
| `regard <command>` | Typing `regard` in a terminal starts `Regard.com` (next to `Regard.exe`, built from `src/Regard.Cli.Host`): a plain console program with the same commands. A terminal waits for it, so pipes, redirection and exit codes work. |

There is one program for the user: `Regard.exe`. `Regard.com` is its console companion, see below.

### Why there is also Regard.com

A terminal does not wait for a window program: `Regard.exe` returns to the prompt at once, so `regard contact list --json > x.json`, `regard tasks | findstr` and `$LASTEXITCODE` would not work reliably. A console program is waited for. When a name has no extension, the terminal looks for `.com` before `.exe` (this is how Visual Studio's `devenv.com` works). So `Regard.com` is a small console program with the same name next to `Regard.exe`: `regard ...` finds it first. It is a copy of the apphost of `Regard.Console.dll`, so there is one set of dlls and no second program name. Double-clicking or starting `Regard.exe` still opens the window, and `Regard.exe <command>` still runs the command in its own process.

Output is UTF-8. The command words and option names are English; texts for people (help, messages, table headers) are in English or German, see [Language](#language).

## Language

The text language of the command line is chosen in this order:

1. `--lang en|de` on the command line (any position, one run only);
2. the environment variable `REGARD_LANG` (`en` or `de`; any other value is skipped);
3. the setting `Language` in `<data folder>\ui-settings.json` (the same value the Settings page writes: `system`, `en` or `de`); `regard settings language de` changes it;
4. the Windows display language (German for every `de-*` culture, English for anything else);
5. English.

Only texts for people change with the language (help, messages, errors, table headers, history entries Regard writes itself such as "Contact changed", dates in tables). **`--json` output is language-neutral**: property names, kinds and types are stable keys (`call`, `meeting`, `high`, `business`, ...), dates are ISO 8601, a status shows its stored label; only the `message` and `error` fields (and the explanatory `detail`/`reason` texts of `check` and `duplicates list`) follow the language. German public-holiday names follow the language too (the holidays are the German states' ones, the names are translated). Words typed as option values are accepted in both languages (`--type call` and `--type Anruf` are the same; `--where "plz^=777"` and `zip^=777` too).

## Global options

| Option | Meaning |
|---|---|
| `--demo` | Use the demo data (`%LOCALAPPDATA%\Regard\Demo`, generated on first use with fictional data). |
| `--data-dir <dir>` | Use this data folder (`regard.db` + `attachments\`). Order: `--data-dir`, env `REGARD_DATA_DIR`, demo folder, `%LOCALAPPDATA%\Regard`. **A folder chosen this way must already hold Regard data** (`regard.db` with the Regard tables; exit 1 otherwise, nothing is created): a typo in a scheduled task must not "succeed" on an empty database. This applies to `--data-dir` and to the environment variable `REGARD_DATA_DIR` alike (the message names the variable). Only the default folder `%LOCALAPPDATA%\Regard` is created on the first start. `backup restore` is the exception (it creates the folder, see below). |
| `--create` | The folder may be new (or empty, or hold foreign files but no `regard.db`); an empty database is created. A `regard.db` that is not a Regard database is never touched, also with `--create`. |
| `--json` | Machine-readable output: one JSON value per command (object or array), camelCase, enums and kinds as text, dates ISO 8601, see [JSON conventions](#json-conventions). Errors are `{"error": "...", "exitCode": n}` on stdout. |
| `--yes`, `-y` | Confirms destructive commands. |
| `--lang en\|de` | Language of the output for this run, see [Language](#language). |
| `--help`, `-h` | Help for the command. |

### Exit codes

| Code | Meaning | Examples |
|---|---|---|
| **0** | ok (also: nothing to do) | `contact delete` of a contact that is already in the recycle bin (message "already in the recycle bin", JSON `"deleted": false, "alreadyDeleted": true`); `contact add --if-not-exists` that finds the contact |
| **1** | the command failed | id not found, file missing, database error, `--data-dir` without `regard.db`, damaged backup |
| **2** | wrong usage | unknown command or option, missing or malformed value, a rule of the data refused the input |
| **3** | **confirmation required**: a destructive command was run without `--yes`; nothing was changed | `contact delete 12`, `export xlsx` onto an existing file, `contact merge` (shows the preview first), `backup cleanup`, `attach open` of a program |
| **4** | **needs attention** (only `backup auto status`): the last automatic backup failed or the last success is too old. Meant for monitoring and scheduled tasks; the command itself worked | `backup auto status` |

A script can tell "wrong call" (2) from "needs `--yes`" (3) and "a backup problem to look at" (4). `Regard.com` in a terminal asks `[y/N]` (German: `[j/N]`; `y`, `yes`, `j` and `ja` all count) instead of exit 3; `Regard.exe` and redirected input never ask. Human-readable errors go to stderr, with `--json` the error object goes to stdout.

A repeated delete is not an error only where the state is known: `contact delete` of a contact already in the recycle bin exits 0. A **missing** id (`activity delete`, `history delete`, `note delete`, `attach remove`, `contact purge` after the purge) is still exit 1, because a deleted row cannot be told from one that never existed.

Dates (all commands, one parser in `Regard.Core`): `02.03.2026`, `02.03.26` (two-digit years are 20yy), `2026-03-02`, each with an optional time `14:30` after a space or a `T` (`02.03.26 14:30`, `2026-03-02T14:30`); the words `today`, `tomorrow`, `overmorrow` and `now` (the German `heute`, `morgen`, `übermorgen`, `jetzt` work in every language), optionally with a time (`tomorrow 14:30`). Local time, no time zone suffix. A date without a time is 00:00 of that day (an appointment of type task, a whole day for `--to`). IDs are the numbers shown in the first column.

In `cmd.exe` quote `^`: `--where "zip^=777"`.

## Query options

Used by `contact list`, `contact search`, `export xlsx` and `search saved save`.

| Option | Meaning |
|---|---|
| `--text T` | Quick search over name, company, city, ZIP, phone, email, notes, tags (prefix match, umlaut tolerant). `contact search kessler` is the same as `--text kessler`. |
| `--status A,B` | Status codes or labels (`status list`); any of them. |
| `--where "field op value"` | Condition, repeatable, all conditions must match. Fields: `zip name company city status phone email tag` (German aliases `plz firma ort telefon schlagwort` are accepted). Operators: `^=` begins with, `~=` contains, `==` is, `?` is empty (`"telefon?"`). |
| `--sort col`, `--desc` | `company name zip city status phone lastreached` (`firma plz ort telefon erreicht` work too). |

## Commands

### Contacts

```
contact list   [query options]
contact search <text> | --text T [query options]
contact show   <id>
contact add    [--last-name N] [--first-name V] [--company F] [--kind person|company] [--salutation A] [--title T]
               [--job-title P] [--department D] [--status CODE] [--referred-by X] [--last-result T]
               [--address-label L --street S --zip P --city O --country L] [--phone N --phone-label L] [--email A --email-label L] [--tag T,T]
               [--if-not-exists]
contact edit   <id> [same field options; an empty value clears a field; address options change the first address]
contact delete <id> --yes      (recycle bin)
contact restore <id>
contact deleted                (list the recycle bin)
contact purge <id> --yes       (delete for good; only from the recycle bin)
contact purge --all --yes      (empty the recycle bin)
contact mail <id> [--email-index N] [--subject S] [--body B] [--print] [--log]
```

`contact mail` writes an email to a contact: it builds a `mailto:` link (RFC 6068: address, subject and body percent-encoded; an address with a line break, comma, space or similar is refused with exit 2 and nothing is opened) and opens it in the default mail program. `--email-index` picks the address (1-based as in `contact show`, default 1). `--print` only prints the link (`--json`: `{"id", "displayName", "address", "uri"}`) and opens nothing, which is how scripts and the tests use it. Nothing is written to the history unless `--log` is given (one history entry of type `email`, subject = `--subject` or "Email written"). If Windows has no mail program registered the command fails with exit 1 and a message that says so.

`contact add --if-not-exists` makes imports repeatable: it uses **the same rules as `duplicates list`**. When an active contact exists that the new one would duplicate (same company with legal form ignored and same ZIP; same email address; same phone number; same last name, first name and city), nothing is created and the existing contact is reported (`{"id": 12, "displayName": "...", "created": false}`, exit 0). Another person of the same company and ZIP is **not** the same contact: the colleague is created. A generic address (`info@`, `office@` ...) or a central phone number never makes two people one. A new contact answers `"created": true`. A candidate with none of these keys (no email, phone, ZIP or city) is always created. Without the flag every call creates a contact.

A contact needs `--last-name` or `--company`; a `--status` must exist. These rules (like all others) live in `Regard.Core`: the CLI shows the message (current language) of the rule that refused the input, exit code 2 (exit code 1 when the input names something that does not exist, such as a linked contact). `contact edit` writes one history entry "Contact changed" (German: "Kontakt geändert"), like the editor.

`contact purge` removes the contact with its phones, addresses, notes and history, the activities that are linked **only** to it, and every attachment file that no entry references any more. Activities shared with other contacts stay. It refuses a contact that is not in the recycle bin.

**Purge is permanent in the database file, too** (GDPR Art. 17): freed pages are overwritten (`PRAGMA secure_delete`), the full-text index is rebuilt, then the database is compacted (`VACUUM`) and the write-ahead log emptied, so the text of the purged contact is no longer in `regard.db` (a test searches the file bytes). This does **not** reach existing backup zips, older `*.pre-restore-*` folders (see `backup cleanup`) or copies that Windows (shadow copies, file history) or the NAS keep: delete those separately.

### Data care and data protection

```
check [--limit N] [--kind kind] [--include-ignored]   (quality report: score 0-100, counts per kind, the affected contacts; --limit 0 = all)
check ignore <contact-id> <kind> | check unignore <contact-id> <kind>   (accept / take back one kind of issue at one contact)
duplicates list [--include-ignored]       (groups of possible duplicates with reason and confidence)
duplicates ignore <id> <id>...            (remember a group as "no duplicates": it leaves the list)
duplicates unignore <id> <id>...          (take the group back)
contact merge <keep> <id>... [--take field=id]... --yes
contact export <id> --out <file.zip|folder>
```

`check` looks at active contacts: missing first name / phone / email / address / status, invalid email or phone number, address without ZIP or city (**issues**) and, separately, no history for two years and open activities in the past (**suggestions**, `category: careHint`). Only issues count for the score: every issue has a weight (1 cosmetic, 2 incomplete, 3 wrong), a contact's damage is the sum of its weights divided by 4 (at most 1), and the score is 100 minus the share of damaged contacts in percent (99 of 400 contacts without an email address: 88, "Gut"). Bands: 95 and up very good, 85 good, 70 fair, below that poor. `check ignore` accepts an issue per contact and kind: it leaves the list and the score until `check unignore`; `--include-ignored` lists them too (`ignored: true`, still not in the score). Each issue in `--json` carries `category`, `company` and the first `phone`. In `--json`, kinds are camelCase everywhere (`missingEmail`, `noHistoryForYears`, ... also in `counts` and in the answers of `check ignore`/`unignore`); `--kind` accepts them in any case. The table shows 20 issues unless `--limit` says otherwise; `--json` returns all issues unless `--limit` is given, and then honours it (`issueCount` is always the total). Kinds: `MissingFirstName MissingLastNameAndCompany MissingPhone MissingEmail InvalidEmail InvalidPhone MissingAddress MissingZipOrCity NoStatus NoHistoryForYears OverdueOpenActivity`.

`duplicates list` rules (confidence): same email address (90), same company without legal form and same ZIP (80), same phone number of at least six digits (70), same last name + first name + city (60). **Names decide**: an email address links two contacts only when the person names agree (spelling variants such as Maier/Meier/Mayer count as agreeing) or when one side has no person name; two different people (Uwe and Ute Schulz) sharing a family address are no duplicates. A generic mailbox (`info`, `office`, `kontakt`, `mail`, `zentrale`, `vertrieb`, `service`, `sales`) links only two company records or the same person twice, never two different people. A phone number links only the same person twice or two company records (a central number is shared by colleagues). Two different people of one company are never duplicates. Links form groups, but a group **never mixes different companies** (no chain over a shared address into another firm). The reason names the rules that linked the group, the confidence is the best one. Deleted contacts are ignored.

`duplicates ignore` remembers a group of contact ids as "not duplicates" (`{"contactIds": [...], "ignored": true}`); the group disappears from `duplicates list` (and from the data care page) until `duplicates unignore`, `--include-ignored` shows it with `ignored: true`. A group that gets a new member later is a different group and shows up again; a smaller part of an ignored group stays hidden.

`contact merge` moves phones, emails, addresses, contact persons and tags (without duplicates), history, notes, activity links and, with them, attachments to the contact `<keep>`; the other contacts go to the recycle bin (`contact restore` brings back the empty shell). One history entry "Contacts merged" (German: "Kontakte zusammengeführt") is written. Scalar fields (`Kind Salutation Title FirstName LastName Company JobTitle Department Status ReferredBy LastResult`, also written `first-name`) keep the value of `<keep>`; a blank one is filled from the first other contact that has a value; `--take company=9` takes the value of contact 9 instead. **Without `--yes` nothing is changed**: the plan is printed (with `--json` as a JSON object with `"confirmationRequired": true`) and the exit code is **3**.

`contact export` writes everything stored about one person (access request, Art. 15; portability, Art. 20): `contact.json` (all fields, phones, emails, addresses, contact persons, tags, notes, history, activities) and the attachment files in `attachments/`. A target ending in `.zip` makes a zip, anything else a folder. A target inside the data folder is refused; an existing zip asks for `--yes`.

```powershell
regard contact add --company "Sample Ltd" --zip 10115 --city Berlin --status PRO --tag VIP
regard contact list --status CUS --where "zip^=101" --sort city
regard contact edit 12 --status CUS --city Hamburg
regard contact delete 12 --yes
```

### Parts of a contact

```
phone   add <contact> --number N [--label L]
phone   remove <contact> (--index N | --id N | --number N)
email   add <contact> --address A [--label L]
email   remove <contact> (--index N | --id N | --address A)
address add <contact> [--label L] [--street S] [--zip P] [--city O] [--country L]
address remove <contact> (--index N | --id N)
person  add <contact> --name N [--job-title T] [--phone P] [--email E] [--note T]
person  remove <contact> (--index N | --id N | --name N)
tag     add <contact> --name T
tag     remove <contact> --name T
tag     list
```

Labels are stored as keys (`business`, `mobile`, `custom-7` for a label you made); `--label` takes the key, the name, or the word of either language (`Mobil`, `mobile`), see [Labels](#labels). Without `--label` a new row gets the default label of its list. `--kind` (and `--phone-kind`, `--email-kind`, `--address-kind`) are the older names of the same options. `--index` is the 1-based number shown by `contact show`. Row ids change when a contact is saved, so use `--index` or the value rather than an id from an earlier call.

### Appointments, tasks, calendar

```
activity list [--contact id] [--from D --to D] [--type meeting|call|task] [--done | --open]
activity show <id>
activity add  --subject T [--type ...] [--start D] [--end D | --duration minutes] [--all-day] [--location O]
              [--priority low|normal|high] [--details T] [--contact id[,id]]
activity edit <id> [same options; --contact replaces the linked contacts; --timed clears all-day]
activity complete <id> [--result T]      (the result becomes a history entry per linked contact, with the same attachments)
activity delete <id> --yes
tasks [--bucket overdue|today|week|later|open]
calendar [--from D] [--to D]
```

`activity list` without options lists all open items. `tasks` without `--bucket` prints overdue, today and the next 7 days. `calendar` defaults to today until in 7 days; a date-only `--to` includes that whole day.

Rules checked by Core: the subject is required, the end must not be before the start, type and priority must be known values, linked contacts must exist and not be in the recycle bin. Activities (in `activity list`, `tasks`, `calendar`) are hidden when **all** their linked contacts are in the recycle bin; activities without contacts stay. `activity complete` writes no history entry for contacts in the recycle bin.

**All-day items** (`--all-day`): `--start` is the first day and `--end` the last day, both included (`--start 2026-03-10 --end 2026-03-12 --all-day`). They are stored as 00:00 local time of the first day up to 00:00 of the day after the last day (exclusive), also across the clock change (29.03.2026, 25.10.2026). `activity show --json` therefore shows an end at 00:00 of the following day.

```powershell
regard activity add --type call --subject "Call back quote" --start 2026-03-02T09:30 --duration 15 --contact 12
regard activity complete 40 --result "Quote accepted"
regard calendar --from 2026-03-02 --to 2026-03-08 --json
```

### History, notes, attachments

```
history list <contact> [--type call|meeting|visit|letter|email|note|task|other]
history add  <contact> --type T --subject S [--details D] [--date D]
history edit <history id> [--type T] [--subject S] [--details D] [--date D]
history delete <history id> --yes
note list   <contact>
note add    <contact> --text T
note edit   <note id> --text T
note delete <note id> --yes
attach add  (--activity id | --history id) --file <path>      (the file is copied into the attachment folder)
attach list (--activity id | --history id | --contact id)
attach open <attachment id> [--path-only] [--yes]             (opens with the program of the file type)
attach reveal <attachment id> [--path-only]                   (Explorer with the file selected; does not open it)
attach remove <attachment id> --yes
attach cleanup [--yes]                                        (orphan files in the attachment folder)
```

`attach open` refuses programs, scripts, shortcuts, macro Office files, disk images and packages (`.exe .bat .cmd .com .scr .msi .ps1 .vbs .js .jse .wsf .lnk .url .hta .reg .jar .cpl .pif .docm .xlsm .pptm .dotm .iso .img .vhd .vhdx .msix .appx .appinstaller .chm .dll .sys .scf .library-ms .settingcontent-ms .application .gadget .msp .mst`) without `--yes` (exit 3; a console asks `[y/N]`). The list also covers pages and images that run script (`.html .htm .svg`), more script hosts and launchers (`.vbe .wsh .xll .rdp .msc .py .pyw .ps1xml .psc1 .website .appref-ms .jnlp`). `attach reveal` is the safe alternative. `--path-only` never launches anything.

`attach cleanup` lists files in the attachment folder that no database row references; with `--yes` it deletes them. Only files whose name is one Regard generates (hex id and a short extension) are ever deleted, and only when they are older than 24 hours: anything else in the folder is left alone, and a file that is just being added is never taken for an orphan. Rows whose file is missing are only reported. `backup create` runs the same cleanup first.

### Saved searches and export

```
search saved list
search saved save --name N [query options]     (same name overwrites)
search saved run <id|name>
search saved delete <id|name> --yes
export xlsx --out <file.xlsx> [--columns company,name,zip,city,status,phone,phonelabel,email,emaillabel,lastreached] [query options]
```

`export xlsx` writes the same rows, in the same order, as `contact list` with the same options; without `--columns` all columns. It refuses to overwrite an existing file without `--yes` (exit 3), like `backup create`. In `--json` the columns are named in English (`Company, Name, Zip, City, Status, Phone, PhoneLabel, Email, EmailLabel, LastReached`); `--columns` takes the English name or its German alias (`firma`, `plz`, `ort`, `telefon`, `telefonlabel`, `erreicht`). `PhoneLabel` and `EmailLabel` are the label of the first phone number and email address in the language of the output. The sheet name and column titles of the Excel file follow the language.

```powershell
regard search saved save --name "ZIP 777 customers" --status CUS --where "zip^=777"
regard export xlsx --out customers.xlsx --status CUS --where "zip^=777" --columns company,name,city,phone
```

### Backup, status, statistics, demo

```
backup create --out <file.zip|folder> [--keep N]   (database + attachments; overwriting a file needs --yes)
backup auto [--enable|--disable] [--target <folder>] [--keep N] [--interval-hours N]   (automatic backup: show or change the settings)
backup auto status                          (due? needs attention? last result, existing backups; exit 4 = needs attention)
backup auto run [--force]                   (back up now if due; --force: always, into the configured folder, with rotation)
backup restore --from <file.zip> [--overwrite --yes]
backup cleanup [--days N] [--dry-run] --yes         (delete earlier states left by a restore, default: older than 30 days)
status list | status add --code C --label L [--color #RRGGBB] [--sort N] | status edit <code> [...] | status delete <code> --yes
                                            (code: 1-8 letters or digits; the Settings page has the same functions)
labels list [--category phone|email|address] | labels add <list> <name> | labels rename <list> <label> <new name>
labels move <list> <label> --to N | labels hide|unhide <list> <label> | labels delete <list> <label> --yes | labels default <list> <label>
                                            (labels of phone numbers, email addresses and addresses; Settings > Labels has the same functions)
stats                                       (counters and the data folder)
demo reset --yes                            (only together with --demo; real data is never reset)
help [command] | --version
settings language [system|en|de]           (show or set the language; the window uses it after a restart)
```

`backup restore` goes only into **a new or empty folder, or a Regard data folder**. A folder with other files (documents, a `regard.db` that is not Regard's) is refused with exit 1, also with `--overwrite --yes`, and nothing in it is touched. A Regard data folder that already holds data needs `--overwrite --yes`. Close the Regard window before restoring into its data folder.

**Backups with rotation.** `--out` may contain the placeholders `{date}` (`2026-03-02`), `{time}` (`0805`) and `{datetime}` (`2026-03-02_0805`), or be a folder (a path ending in `\` or an existing folder): the file is then called `regard-backup-YYYY-MM-DD_HHmmss.zip` (with seconds; when that name is taken `-1`, `-2` ... is appended, so a backup never overwrites another). With `--keep N` only the newest N files with such a name (the older `..._HHmm.zip` and `..._HHmm-ss.zip` names count too) in that folder are kept, ordered by the time in the name; other files are never touched. A `*.zip.tmp` left by a cut-off backup (older than an hour) is deleted at the next run in that folder. `--keep` needs the folder form or that file name (exit 2 otherwise).

**Automatic backup.** On by default and without a question: the app backs up every 24 hours (first check a minute after the start, then hourly, once more at a clean shutdown) into `%USERPROFILE%\Documents\Regard Backups` (the demo into `Regard Demo Backups` next to the demo data folder) and keeps the newest 10 files named `regard-backup-YYYY-MM-DD_HHmmss.zip` (`-1`, `-2` ... when the name is taken). The settings live in **`<data folder>\settings.json`** (keys `autobackup.*`: `enabled`, `target`, `keep` (1-100), `intervalHours`, the time of the last success and the last result), **not in the database**, so that restoring an older backup can never change them: a restore replaces `regard.db` and `attachments\` but carries `settings.json` and `ui-settings.json` over to the restored folder. Databases of earlier versions that still hold the values in table `meta` are migrated on first use (the values move to `settings.json`, the rows are deleted; a value already in `settings.json` wins). Backups do not contain `settings.json`. `backup auto run` does what the app does (never needed in addition to the app, but handy for a scheduled task): it backs up when the last success is older than the interval **or the last try failed**. A failed run is recorded and ends with exit **1** (message "Automatic backup failed: ...", no .NET type names); it is **due again immediately**, so a scheduled task that repeats after five minutes really retries and never reports "nothing due, exit 0" for a broken target (only the app's own timer waits half an hour after a failure). `backup auto status` is the monitoring command: `due`, `needsAttention`, `lastResult`, `lastRunUtc`, `lastAttemptUtc`, the target check and the number of backups; exit 0 when all is well, **4** when the last try failed or the last success is older than three days (twice the interval for longer intervals). Two runs at once (the app and a task) never back up into the same folder together: the second one waits for its next turn (lock file `<target>\.regard-backup.lock`, taken over after 30 minutes if a machine died). The GUI shows a bar only when `needsAttention` is true.

**The target** (`--target`, also in the settings window) is checked when it is saved: it must be an absolute path (a relative one would silently depend on the folder a task starts in), the drive or share must be reachable, Regard must be able to write there (a small test file is created and removed) and it must not be inside the data folder (exit 2; the other problems exit 1 with a sentence in the current language). Two **warnings** (shown, not errors; stderr as `Note: ...`, in `--json` the array `warnings` with `kind` `sameDrive` or `cloudSync`): the target is on the same physical drive as the data (a drive failure takes both), or in a cloud-sync folder (OneDrive, Dropbox, iCloud Drive, Google Drive: the unencrypted backups leave the PC). `settings holidays [--region BW] [--list]` sets the state whose public holidays the calendar marks (default Baden-Württemberg). `settings language [system|en|de]` shows or sets the language setting (see [Language](#language)).

**Security note on backups:** a backup zip is **not encrypted**. It contains every contact, note and attachment in plain text. Keep it on an encrypted drive (BitLocker) or an encrypted NAS share and mind cloud syncs of that share. A purge (`contact purge`) does not remove a contact from backups that were made before.

Safety of backup and restore:

- `backup create` writes `<file>.tmp` and renames it when the zip is complete, so an existing backup is never half overwritten. A target inside the data folder is refused (exit 2). The temporary database snapshot lives in `<data folder>\.tmp\` (not in the shared `%TEMP%`) and is deleted in every case; leftovers of a crash are removed at the next start.
- `backup restore` accepts only entries that Regard writes: `regard.db` and `attachments/<generated name>` (no `:` alternate data streams, no sub folders, no device names such as `CON`, no duplicates, no backslashes). A backup larger than 2 GB unpacked, with more than 100 000 entries, with an extreme compression ratio (zip bomb) or that does not fit on the disk is refused with a message before anything is extracted (exit 1). It extracts into a staging folder next to the data folder, runs `PRAGMA integrity_check`, checks that the schema is not newer than this Regard, checks that every stored attachment name is one Regard generates (a manipulated backup with `..\` or absolute paths is refused, exit 1), and only then swaps the folders by rename. The previous data stays as `<data folder>.pre-restore-<yyyyMMdd-HHmmss>` (only the newest one is kept; Regard deletes those older than 30 days at startup, `backup cleanup` does it on demand). A corrupt zip, a zip without `regard.db`, a damaged database or a newer schema leaves the current data untouched (exit 1).
- Attachment files are only ever opened or deleted below `<data folder>\attachments\`; a database row with another path is treated as damaged and ignored.
- `demo reset` and every `--demo` run check the folder: the real folder `%LOCALAPPDATA%\Regard` is never a demo folder, a folder with contacts but without the demo flag in its database (table `meta`, key `demo`) does not start in demo mode (exit 1), and a reset needs both the database flag and the file `demo.marker`.

## Labels

Phone numbers, email addresses and addresses each carry a **label** (business, mobile, ...). `labels list` shows the three lists; `--json` gives `category key label builtinKey sort hidden isDefault inUse`. The built-in labels are `business mobile fax private central` (phone), `business private` (email) and `business private invoice delivery` (address). A built-in label shows in the language of the output until you rename it (`builtinKey`, like the statuses). `labels add` creates your own (stored as `custom-<n>`, unique per list, at most 40 characters); `labels rename` changes a name and never the key, so contacts keep their label; `labels move --to N` sets the position (1 = first); `labels hide` takes a label out of the pick lists (contacts that have it keep it; the default cannot be hidden); `labels delete --yes` removes a label of yours that no phone number, email address or address uses (built-in ones and labels in use: hide them); `labels default` chooses the label a new row starts with (business at the start). A label is addressed by its name or key; a built-in one also by its English or German word. A key an old database stores that is not in the table is shown as it is.

A contact is valid as soon as **one field** is filled in: first name, last name, company, a phone number, an email address, a line of an address or a contact person (`contact add --email a@example.org` works). Without a name the list shows the email address, then the phone number, then "(no name)" / "(ohne Namen)".

## Statuses

A new database starts with five generic statuses: `CUS` Customer, `PRO` Prospect, `SUP` Supplier, `PAR` Partner and `OTH` Other. Add your own with `status add` (code of 1-8 letters or digits, a label, a colour), rename or recolour any of them with `status edit`, delete one with `status delete` once no contact uses it. The five carry a **built-in key** (`customer prospect supplier partner other`, `status list --json` shows it as `builtinKey`): as long as the stored label is still the one the status was created with, the label is shown in the language of the output ("Kunde" in German); after you rename it, your word is shown in every language. The JSON `label` is always the stored one. Databases that were created before the keys existed keep their statuses exactly as they are (migration 6 only adds the key to a status that still has the code and the English label of the seed).

`contact add --if-not-exists` and the duplicate search do not scan the contacts: they look the candidate up through indexes (email, phone, ZIP + company key, name key), so the cost of a check does not grow with the number of contacts (a benchmark, `tools\test-all.ps1 -Perf`, does 100 checks among 5 000 contacts in well under a second).

## Scheduled tasks and scripts (PowerShell)

Use `Regard.com` with its full path (not `Regard.exe`: Windows does not wait for a window program, so no output and no exit code; and `.\` is needed because the current folder is not searched). Name the data folder explicitly. Example of a daily backup that fails loudly (Windows PowerShell 5.1 compatible):

```powershell
$rc   = 'C:\Program Files\Regard\Regard.com'
$data = "$env:LOCALAPPDATA\Regard"
$nas  = '\\nas\sicherung\regard\'

& $rc --data-dir $data backup create --out $nas --keep 14      # a typo in $data is exit 1, no empty database is created
if ($LASTEXITCODE -ne 0) {
    Write-EventLog -LogName Application -Source 'Regard' -EventId 1 -EntryType Error -Message "Regard backup failed ($LASTEXITCODE)"
    exit $LASTEXITCODE
}
```

Notes: `ConvertFrom-Json` returns an array as one object in Windows PowerShell 5.1: use `($json | ConvertFrom-Json) | ForEach-Object { ... }`. `>` writes with another encoding (BOM) in 5.1; with `cmd` `>` or `Out-File -Encoding utf8` the output is clean, or use `--out` options of the commands.

## JSON conventions

- One JSON value per command, UTF-8, no BOM; property names camelCase; dates ISO 8601 with offset; ids are numbers.
- **Enum values are camelCase text everywhere**: issue kinds (`missingEmail`), score bands (`veryGood`, `good`, `fair`, `poor`), warning kinds (`sameDrive`, `cloudSync`), category (`dataQuality`, `careHint`); also as keys (`check` → `counts`).
- `--limit` (only `check`) applies to the table **and** to JSON when given; JSON without it returns everything. `issueCount` is the total before the limit.
- **Every exit 3 answer** is `{"confirmationRequired": true, "message": "...", "error": "...", "exitCode": 3}` (`contact merge` adds `keep`, `merge`, `merged: false`, `fields`: the preview). Every other error is `{"error": "...", "exitCode": n}`; a failed `backup auto run` answers one object `{"ran", "ok": false, "message", "error", "exitCode": 1}`.
- `contact show` has `displayName` and `statusLabel` (the **stored** label, null without status) next to the contact's fields, like `contact list`.
- **Stored values are keys**: history and activity types (`call meeting visit letter email note task other`), priorities (`low normal high`), kinds of phones, emails and addresses (`business private mobile fax central invoice delivery`). Earlier versions stored German words; migration 7 converted them. Free text (subjects, notes, names, tags, status labels) is never translated.
- Status commands that report a state without failing (`backup auto status`) put the state in the fields (`due`, `needsAttention`), the exit code is 0 or 4.

## JSON shapes

- List commands (`contact list`, `history list`, `note list`, `activity list`, `status list`, ...): an array of objects. `contact list` rows: `id company displayName zip city statusCode statusLabel statusColor mainPhone mainEmail mainPhoneKind mainEmailKind lastReached`.
- `contact show`: the contact with `phones`, `emails`, `addresses`, `contactPersons`, `tags`, `displayName`, `statusLabel`.
- `activity show`: `{ "activity": {...}, "attachments": [...] }`; `tasks`: `{ "overdue": [...], "today": [...], "week": [...] }` (with `--bucket`: an array).
- Changes: small objects such as `{"id": 12}`, `{"id": 12, "deleted": true}`.
- Errors: `{"error": "...", "exitCode": 1}`.

## Notes

- The command line opens the same database as the window. Two writers at once are fine (SQLite WAL); `backup restore --overwrite` needs the window closed.
- `Regard.exe` decides in `Program.Main` before anything of WinUI starts: `CliEntry.IsCliInvocation(args)` is true for a known command word, `help` or `--version` (after global options such as `--demo`), false for no arguments and for GUI arguments (`--demo`, `--demo-reset`, `--page`, `--select`, `--capture`).
