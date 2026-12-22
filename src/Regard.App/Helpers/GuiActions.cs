namespace Regard.App.Helpers;

/// <summary>
/// Identifiers of the actions a user can start in the window. UI-free on purpose: the App tests link this file and check it against
/// <c>docs/parity.md</c> in both directions: every identifier here needs a row there (the row starts with the identifier in backticks,
/// its second column names the CLI command), and every identifier written in the table must exist here.
/// A new GUI action = a new constant here + a row in docs/parity.md + the CLI command.
/// </summary>
public static class GuiActions
{
    // contacts
    public const string ContactsList = "contacts.list";
    public const string ContactsSearch = "contacts.search";
    public const string ContactsFilter = "contacts.filter";
    public const string ContactsShow = "contacts.show";
    public const string ContactsNew = "contacts.new";
    public const string ContactsEdit = "contacts.edit";
    public const string ContactsDelete = "contacts.delete";
    public const string ContactsRestore = "contacts.restore";
    public const string ContactsPurge = "contacts.purge";
    public const string ContactsPurgeAll = "contacts.purge-all";
    public const string ContactsExportXlsx = "contacts.export-xlsx";
    public const string NotesAdd = "notes.add";
    public const string NotesEdit = "notes.edit";
    public const string NotesDelete = "notes.delete";

    // calendar, tasks, history, attachments
    public const string CalendarShow = "calendar.show";
    public const string TasksShow = "tasks.show";
    public const string ActivitiesNew = "activities.new";
    public const string ActivitiesEdit = "activities.edit";
    public const string ActivitiesComplete = "activities.complete";
    public const string ActivitiesDelete = "activities.delete";
    public const string HistoryAdd = "history.add";
    public const string AttachmentsAdd = "attachments.add";
    public const string AttachmentsOpen = "attachments.open";

    // settings
    public const string SettingsBackupCreate = "settings.backup-create";
    public const string SettingsBackupRestore = "settings.backup-restore";

    // W5: quick actions, person export, new status in the editor, one-click backup, data quality page
    public const string ContactsQuickCall = "contacts.quick-call";
    public const string ContactsQuickAppointment = "contacts.quick-appointment";
    public const string ContactsQuickNote = "contacts.quick-note";
    public const string ContactsPersonExport = "contacts.person-export";
    public const string ContactsStatusNew = "contacts.status-new";
    public const string SettingsBackupNow = "settings.backup-now";
    public const string QualityShow = "quality.show";
    public const string QualityDuplicates = "quality.duplicates";
    public const string QualityMerge = "quality.merge";
    public const string QualityOpenContact = "quality.open-contact";

    // W5b: automatic backup settings, holiday state, ignoring data quality hints
    public const string SettingsAutoBackupToggle = "settings.autobackup-toggle";
    public const string SettingsAutoBackupTarget = "settings.autobackup-target";
    public const string SettingsAutoBackupKeep = "settings.autobackup-keep";
    public const string SettingsAutoBackupOpenFolder = "settings.autobackup-open-folder";
    public const string SettingsHolidayRegion = "settings.holiday-region";
    public const string QualityIgnore = "quality.ignore";
    public const string QualityUnignore = "quality.unignore";
    public const string QualityShowIgnored = "quality.show-ignored";

    // W5c-B: restore from the list of automatic backups, ignore a group of possible duplicates
    public const string SettingsBackupRestoreListed = "settings.backup-restore-listed";
    public const string QualityDuplicatesIgnore = "quality.duplicates-ignore";

    // W7-B: write an email from a contact, language of the app
    public const string ContactsMail = "contacts.mail";
    public const string SettingsLanguage = "settings.language";

    // W7-C: updates (Settings > Updates)
    public const string UpdateCheck = "update.check";
    public const string UpdateInstall = "update.install";
    public const string UpdateAutoCheck = "settings.update-auto-check";
    // W9: the update dialog and the automatic install
    public const string UpdateSkip = "update.skip";
    public const string UpdateRemind = "update.remind";
    public const string UpdateAutoInstall = "settings.update-auto-install";

    // W8: labels (kinds) of phone numbers, email addresses and addresses
    public const string SettingsLabelsAdd = "settings.labels-add";
    public const string SettingsLabelsRename = "settings.labels-rename";
    public const string SettingsLabelsMove = "settings.labels-move";
    public const string SettingsLabelsHide = "settings.labels-hide";
    public const string SettingsLabelsUnhide = "settings.labels-unhide";
    public const string SettingsLabelsDelete = "settings.labels-delete";
    public const string SettingsLabelsDefault = "settings.labels-default";
    public const string ContactsLabelNew = "contacts.label-new";

    /// <summary>Every identifier; keep in sync with the constants above (a test fails when a row or an identifier is missing).</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        ContactsList, ContactsSearch, ContactsFilter, ContactsShow, ContactsNew, ContactsEdit, ContactsDelete, ContactsRestore,
        ContactsPurge, ContactsPurgeAll, ContactsExportXlsx, NotesAdd, NotesEdit, NotesDelete,
        CalendarShow, TasksShow, ActivitiesNew, ActivitiesEdit, ActivitiesComplete, ActivitiesDelete, HistoryAdd, AttachmentsAdd, AttachmentsOpen,
        SettingsBackupCreate, SettingsBackupRestore,
        ContactsQuickCall, ContactsQuickAppointment, ContactsQuickNote, ContactsPersonExport, ContactsStatusNew, SettingsBackupNow,
        QualityShow, QualityDuplicates, QualityMerge, QualityOpenContact,
        SettingsAutoBackupToggle, SettingsAutoBackupTarget, SettingsAutoBackupKeep, SettingsAutoBackupOpenFolder, SettingsHolidayRegion,
        QualityIgnore, QualityUnignore, QualityShowIgnored,
        SettingsBackupRestoreListed, QualityDuplicatesIgnore,
        ContactsMail, SettingsLanguage,
        UpdateCheck, UpdateInstall, UpdateAutoCheck, UpdateSkip, UpdateRemind, UpdateAutoInstall,
        SettingsLabelsAdd, SettingsLabelsRename, SettingsLabelsMove, SettingsLabelsHide, SettingsLabelsUnhide, SettingsLabelsDelete, SettingsLabelsDefault, ContactsLabelNew,
    ];
}
