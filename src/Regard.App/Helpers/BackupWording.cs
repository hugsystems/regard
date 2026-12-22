using Regard.Core.Backup;

namespace Regard.App.Helpers;

/// <summary>UI-free sentences about backups that depend on the automatic backup settings (tested without WinUI).</summary>
public static class BackupWording
{
    /// <summary>
    /// How long an older backup can still hold a contact that was deleted for good: the oldest kept backup is replaced after
    /// <c>keep</c> runs, one per interval. At least one day.
    /// </summary>
    public static int DaysUntilReplaced(AutoBackupSettings s) => Math.Max(1, (int)Math.Ceiling(s.Keep * s.IntervalHours / 24.0));

    /// <summary>The sentence for the "endgültig löschen" dialogs: older backups still contain the contact(s) until new ones replace them.</summary>
    public static string PurgeNote(AutoBackupSettings s, bool plural) =>
        s.Enabled
            ? L10n.Format(plural ? "Trash.BackupNoteMany" : "Trash.BackupNoteOne", DaysUntilReplaced(s))
            : L10n.Get(plural ? "Trash.BackupNoteManyNoAuto" : "Trash.BackupNoteOneNoAuto");
}
