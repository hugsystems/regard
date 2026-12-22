using System.Globalization;
using System.Text.RegularExpressions;

namespace Regard.Core.Backup;

/// <summary>A backup file in a backup folder (see <see cref="BackupRotation.ListFiles"/>).</summary>
/// <param name="Created">The time in the file name (local time).</param>
public sealed record BackupFile(string Path, string Name, DateTimeOffset Created, long Size);

/// <summary>
/// Naming and rotation of backup files in one folder. New names carry the seconds, <c>regard-backup-YYYY-MM-DD_HHmmss.zip</c>, and a counter
/// when the name is taken (<c>..._HHmmss-1.zip</c>, <c>-2</c>), so a backup never overwrites another. Older Regard versions wrote
/// <c>..._HHmm.zip</c> and <c>..._HHmm-ss.zip</c>; those names are still recognised. Order is always the time in the name, never the text
/// order. Rotation only ever touches files with exactly such a name, never anything else in the folder.
/// </summary>
public static partial class BackupRotation
{
    /// <summary>A leftover <c>.zip.tmp</c> younger than this may belong to a backup that is still being written.</summary>
    public static readonly TimeSpan TempLeftoverAge = TimeSpan.FromHours(1);

    [GeneratedRegex(@"^regard-backup-(\d{4})-(\d{2})-(\d{2})_(\d{2})(\d{2})(\d{2})?(?:-(\d+))?\.zip$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex StandardNamePattern();

    /// <summary>True for a name that rotation owns.</summary>
    public static bool IsStandardName(string fileName) => TryParse(fileName, out _, out _);

    /// <summary>The time and the collision counter of a standard name (a legacy <c>-ss</c> suffix counts as the seconds).</summary>
    public static bool TryParse(string fileName, out DateTime time, out int counter)
    {
        time = default;
        counter = 0;
        var m = StandardNamePattern().Match(fileName);
        if (!m.Success) return false;
        var suffix = m.Groups[7].Success ? int.Parse(m.Groups[7].Value, CultureInfo.InvariantCulture) : 0;
        int seconds;
        if (m.Groups[6].Success) { seconds = int.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture); counter = suffix; }
        else if (m.Groups[7].Success && m.Groups[7].Length == 2) seconds = suffix;   // legacy "..._HHmm-ss.zip"
        else { seconds = 0; counter = suffix; }
        try
        {
            time = new DateTime(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture),
                int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture), seconds);
            return true;
        }
        catch (ArgumentOutOfRangeException) { return false; }
    }

    /// <summary>A file name with the minute only (<c>regard-backup-2026-03-02_0805.zip</c>): the default of "Sicherung erstellen…" and the <c>{datetime}</c> placeholder.</summary>
    public static string FileName(DateTimeOffset now) => $"regard-backup-{now:yyyy-MM-dd_HHmm}.zip";

    /// <summary>The file name of a backup made at <paramref name="now"/> (local time) with seconds: <c>regard-backup-2026-03-02_080512.zip</c>.</summary>
    public static string FileNameWithSeconds(DateTimeOffset now) => $"regard-backup-{now:yyyy-MM-dd_HHmmss}.zip";

    /// <summary>The name for <paramref name="now"/> that does not exist in <paramref name="folder"/> yet: seconds in the name, <c>-1</c>, <c>-2</c> … when it is taken.</summary>
    public static string UniqueFileName(string folder, DateTimeOffset now)
    {
        var stem = $"regard-backup-{now:yyyy-MM-dd_HHmmss}";
        var name = stem + ".zip";
        for (var i = 1; Taken(folder, name); i++) name = $"{stem}-{i}.zip";
        return name;
    }

    private static bool Taken(string folder, string name) =>
        File.Exists(Path.Combine(folder, name)) || File.Exists(Path.Combine(folder, name + ".tmp"));

    /// <summary>The standard-named backups in <paramref name="folder"/>, oldest first (ordered by the time in the name, then the counter).</summary>
    public static IReadOnlyList<string> List(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        return Directory.EnumerateFiles(folder)
            .Select(f => (File: f, Ok: TryParse(Path.GetFileName(f), out var t, out var c), Time: t, Counter: c))
            .Where(x => x.Ok)
            .OrderBy(x => x.Time).ThenBy(x => x.Counter).ThenBy(x => x.File, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.File)
            .ToList();
    }

    /// <summary>The backups of a folder with date and size, newest first (for the list in the settings).</summary>
    public static IReadOnlyList<BackupFile> ListFiles(string folder)
    {
        var list = new List<BackupFile>();
        foreach (var file in List(folder))
        {
            TryParse(Path.GetFileName(file), out var time, out _);
            long size;
            try { size = new FileInfo(file).Length; } catch (IOException) { continue; }
            list.Add(new BackupFile(file, Path.GetFileName(file), new DateTimeOffset(time, TimeZoneInfo.Local.GetUtcOffset(time)), size));
        }
        list.Reverse();
        return list;
    }

    /// <summary>Keeps the newest <paramref name="keep"/> backups (never deletes <paramref name="protect"/>); returns the deleted files.</summary>
    public static IReadOnlyList<string> Rotate(string folder, int keep, string? protect = null)
    {
        var removed = new List<string>();
        if (keep < 1) return removed;
        var all = List(folder);
        foreach (var old in all.Take(Math.Max(0, all.Count - keep)))
        {
            if (protect != null && string.Equals(Path.GetFullPath(old), Path.GetFullPath(protect), StringComparison.OrdinalIgnoreCase)) continue;
            try { File.Delete(old); removed.Add(old); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return removed;
    }

    /// <summary>
    /// Deletes <c>regard-backup-….zip.tmp</c> files older than <paramref name="olderThan"/> (default one hour): a backup that was cut off
    /// (power loss, app closed, drive pulled) leaves one, and no later run would ever touch it. Returns the deleted files.
    /// </summary>
    public static IReadOnlyList<string> CleanupTempLeftovers(string folder, TimeSpan? olderThan = null)
    {
        var removed = new List<string>();
        if (!Directory.Exists(folder)) return removed;
        var limit = DateTime.UtcNow - (olderThan ?? TempLeftoverAge);
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "regard-backup-*.zip.tmp"))
            {
                if (!IsStandardName(Path.GetFileName(file)[..^4])) continue;
                if (File.GetLastWriteTimeUtc(file) > limit) continue;
                try { File.Delete(file); removed.Add(file); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return removed;
    }

    internal static string Invariant(DateTimeOffset value) => value.ToString("o", CultureInfo.InvariantCulture);
}
