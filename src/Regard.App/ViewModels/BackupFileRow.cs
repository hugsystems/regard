using Regard.App.Helpers;
using Regard.Core.Backup;

namespace Regard.App.ViewModels;

/// <summary>
/// One backup file of the automatic backup folder as the settings page lists it: when it was made, how big it is, and a button that restores it.
/// UI-free (tested without WinUI). Date and order come from Core (<see cref="BackupRotation.ListFiles"/>: the time in the file name).
/// </summary>
public sealed record BackupFileRow(string Path, DateTimeOffset Created, long Size, string AgeText)
{
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>"21.12.2026, 14:03 Uhr".</summary>
    public string DateText => L10n.Format("Settings.BackupRowDate", Created.ToString("d", L10n.Culture), Created.ToString("t", L10n.Culture));

    /// <summary>"2,4 MB".</summary>
    public string SizeText => FormatSize(Size);

    /// <summary>"gestern · 2,4 MB": the second line of a row.</summary>
    public string InfoText => AgeText + " · " + SizeText;

    /// <summary>Name of the "Wiederherstellen…" button for the screen reader: says which backup it restores.</summary>
    public string RestoreName => L10n.Format("Settings.RestoreRowName", DateText);

    public static BackupFileRow From(BackupFile file, DateTimeOffset now)
    {
        var days = Math.Max(0, (int)Math.Floor((now.Date - file.Created.Date).TotalDays));
        return new BackupFileRow(file.Path, file.Created, file.Size, SettingsViewModel.DaysAgo(days));
    }

    public static string FormatSize(long bytes)
    {
        var culture = L10n.Culture;
        if (bytes < 1024 * 1024) return Math.Max(1, (long)Math.Round(bytes / 1024.0)).ToString(culture) + " KB";
        if (bytes < 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024)).ToString("0.0", culture) + " MB";
        return (bytes / (1024.0 * 1024 * 1024)).ToString("0.00", culture) + " GB";
    }
}
