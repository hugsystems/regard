using System.Runtime.InteropServices;
using System.Text;
using Regard.Localization;

namespace Regard.Core.Backup;

public enum BackupTargetWarningKind
{
    /// <summary>The target lies on the same physical volume as the data folder: one defect takes both.</summary>
    SameDrive,
    /// <summary>The target folder is synchronised to a cloud service; the unencrypted backups would leave the PC.</summary>
    CloudSync,
}

/// <param name="Service">For <see cref="BackupTargetWarningKind.CloudSync"/>: "OneDrive", "Dropbox", "iCloud" or "Google Drive".</param>
/// <param name="Message">A finished sentence for the user, in the current language.</param>
public sealed record BackupTargetWarning(BackupTargetWarningKind Kind, string Message, string? Service = null);

/// <param name="FullPath">The target as a full path (null when the input was empty).</param>
/// <param name="Error">Null when the target can be used; otherwise a sentence (current language) why not. A folder that does not exist yet is fine
/// when it can be created (the nearest existing parent is checked).</param>
/// <param name="Warnings">Things worth knowing that do not stop the backup (also filled when there is an error, as far as they can be known).</param>
/// <param name="InsideDataFolder">The error is "the target lies in the data folder" (a usage error rather than an environment problem).</param>
public sealed record BackupTargetResult(string? FullPath, string? Error, IReadOnlyList<BackupTargetWarning> Warnings, bool InsideDataFolder = false)
{
    public bool IsValid => Error == null;
}

/// <summary>
/// Checks a folder for the automatic backup: absolute, the drive or share is reachable, writable (a probe file is created and removed),
/// not inside the data folder. Returns warnings (not errors) for a target on the same physical drive as the data folder and for known
/// cloud-sync folders. Used by <c>backup auto --target</c>, the settings page and <see cref="AutoBackupService.UpdateAsync"/>.
/// </summary>
public static class BackupTargetCheck
{
    public static string SameDriveText => Loc.Get("Backup.Target.SameDrive");

    public static string CloudText(string service) => Loc.Format("Backup.Target.Cloud", service);

    // (folder name that marks the service, service name); matched against every segment of the path
    private static readonly (string Marker, string Service)[] CloudMarkers =
    [
        ("OneDrive", "OneDrive"), ("Dropbox", "Dropbox"), ("iCloudDrive", "iCloud"), ("iCloud Drive", "iCloud"),
        ("Google Drive", "Google Drive"), ("GoogleDrive", "Google Drive"), ("Google Drive File Stream", "Google Drive"),
    ];

    private static readonly string[] OneDriveEnv = ["OneDrive", "OneDriveConsumer", "OneDriveCommercial"];

    /// <param name="target">The folder to check.</param>
    /// <param name="dataDir">The data folder (the target must not lie inside it; used for the same-drive warning).</param>
    /// <param name="probe">Create and delete a small test file to prove the folder is writable (default). False checks only paths.</param>
    /// <param name="getEnv">Test hook for the environment (OneDrive variables).</param>
    public static BackupTargetResult Check(string? target, string dataDir, bool probe = true, Func<string, string?>? getEnv = null)
    {
        getEnv ??= Environment.GetEnvironmentVariable;
        var warnings = new List<BackupTargetWarning>();
        if (string.IsNullOrWhiteSpace(target))
            return new BackupTargetResult(null, Loc.Get("AutoBackup.Error.Target"), warnings);

        var text = target.Trim();
        if (!Path.IsPathFullyQualified(text))
            return new BackupTargetResult(null, Loc.Format("Backup.Target.NotAbsolute", text), warnings);

        string full;
        try { full = Path.GetFullPath(text); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new BackupTargetResult(null, UserMessages.Describe(ex, text), warnings);
        }

        // warnings do not need the folder to exist
        warnings.AddRange(Warnings(full, dataDir, getEnv));

        var dataRoot = Path.GetFullPath(dataDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        if ((full.TrimEnd('\\', '/') + Path.DirectorySeparatorChar).StartsWith(dataRoot, StringComparison.OrdinalIgnoreCase))
            return new BackupTargetResult(full, Loc.Format("Backup.Error.InsideDataFolder", dataDir), warnings, InsideDataFolder: true);

        var root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root) || !SafeDirectoryExists(root))
            return new BackupTargetResult(full, Loc.Format("Backup.Target.Unreachable", root), warnings);

        // the nearest existing folder decides whether the target can be created and written
        var existing = full;
        while (!string.IsNullOrEmpty(existing) && !SafeDirectoryExists(existing))
        {
            if (File.Exists(existing))
                return new BackupTargetResult(full, Loc.Format("Backup.Target.IsFile", existing), warnings);
            existing = Path.GetDirectoryName(existing.TrimEnd('\\', '/'));
        }
        if (string.IsNullOrEmpty(existing))
            return new BackupTargetResult(full, Loc.Format("Backup.Target.CannotCreate", full), warnings);

        if (probe)
        {
            var error = Probe(existing);
            if (error != null) return new BackupTargetResult(full, error, warnings);
        }
        return new BackupTargetResult(full, null, warnings);
    }

    private static bool SafeDirectoryExists(string path)
    {
        try { return Directory.Exists(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    private static string? Probe(string folder)
    {
        var file = Path.Combine(folder, ".regard-write-test-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using (var fs = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None)) fs.WriteByte(0);
            File.Delete(file);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            try { File.Delete(file); } catch (Exception) { /* nothing more to do */ }
            return Loc.Get("Backup.Target.NotWritable") + " " + UserMessages.Describe(ex, folder);
        }
    }

    /// <summary>Same-drive and cloud-sync warnings for a target (no file system writes).</summary>
    public static IReadOnlyList<BackupTargetWarning> Warnings(string fullTarget, string dataDir, Func<string, string?>? getEnv = null)
    {
        getEnv ??= Environment.GetEnvironmentVariable;
        var list = new List<BackupTargetWarning>();
        if (SameVolume(fullTarget, Path.GetFullPath(dataDir)))
            list.Add(new BackupTargetWarning(BackupTargetWarningKind.SameDrive, SameDriveText));
        if (CloudService(fullTarget, getEnv) is { } service)
            list.Add(new BackupTargetWarning(BackupTargetWarningKind.CloudSync, CloudText(service), service));
        return list;
    }

    /// <summary>The name of the cloud-sync service whose folder contains <paramref name="fullPath"/>, or null.</summary>
    public static string? CloudService(string fullPath, Func<string, string?>? getEnv = null)
    {
        getEnv ??= Environment.GetEnvironmentVariable;
        var path = fullPath.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        foreach (var name in OneDriveEnv)
            if (getEnv(name) is { Length: > 2 } root
                && path.StartsWith(root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return "OneDrive";

        foreach (var segment in path.Split('\\', '/', StringSplitOptions.RemoveEmptyEntries))
            foreach (var (marker, service) in CloudMarkers)
                // "OneDrive" and "OneDrive - Firma GmbH" both count; a folder that merely contains the word elsewhere does not
                if (segment.Equals(marker, StringComparison.OrdinalIgnoreCase)
                    || segment.StartsWith(marker + " ", StringComparison.OrdinalIgnoreCase)
                    || segment.StartsWith(marker + "-", StringComparison.OrdinalIgnoreCase))
                    return service;
        return null;
    }

    /// <summary>True when both paths are on the same physical volume (same drive letter, or the same volume serial number).</summary>
    public static bool SameVolume(string pathA, string pathB)
    {
        var rootA = Path.GetPathRoot(Path.GetFullPath(pathA));
        var rootB = Path.GetPathRoot(Path.GetFullPath(pathB));
        if (string.IsNullOrEmpty(rootA) || string.IsNullOrEmpty(rootB)) return false;
        if (string.Equals(rootA, rootB, StringComparison.OrdinalIgnoreCase)) return true;
        var serialA = VolumeSerial(rootA);
        var serialB = VolumeSerial(rootB);
        return serialA != null && serialA == serialB;
    }

    /// <summary>The volume serial number of a drive or share root (<c>GetVolumeInformation</c>), or null when unknown.</summary>
    public static uint? VolumeSerial(string root)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var r = root.EndsWith('\\') ? root : root + "\\";
            return GetVolumeInformationW(r, null, 0, out var serial, out _, out _, null, 0) ? serial : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformationW(string rootPathName, StringBuilder? volumeNameBuffer, int volumeNameSize,
        out uint volumeSerialNumber, out uint maximumComponentLength, out uint fileSystemFlags, StringBuilder? fileSystemNameBuffer, int fileSystemNameSize);
}
