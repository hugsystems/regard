using Microsoft.Data.Sqlite;
using Regard.Core.Data;
using Regard.Core.Demo;
using Regard.Localization;

namespace Regard.Core;

/// <summary>The demo mode was asked to touch a folder that does not look like a demo data folder.</summary>
public sealed class DemoGuardException(string message) : Exception(message);

/// <summary>
/// Safety net around <see cref="DemoDataGenerator"/>. Demo data is generated into, and only reset in, folders that are
/// demo folders on two independent counts: the flag <c>demo = 1</c> in the database table <c>meta</c> AND the file
/// <c>demo.marker</c>. The real default folder (<c>%LOCALAPPDATA%\Regard</c>) is never a demo folder, and a folder whose database
/// has contacts but no demo flag is never started in demo mode.
/// </summary>
public static class DemoGuard
{
    public const string MetaKey = "demo";
    public const string MarkerFile = "demo.marker";

    /// <summary>The real default data folder, <c>%LOCALAPPDATA%\Regard</c>.</summary>
    public static string RealDefaultDir(string? localAppData = null) =>
        Path.Combine(localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Regard");

    /// <summary>
    /// Generates the demo data when the folder is empty or new (or regenerates it with <paramref name="reset"/>).
    /// </summary>
    /// <exception cref="DemoGuardException">The folder is the real data folder, has contacts without demo flag, or a reset is not allowed there.</exception>
    public static async Task<DemoDataResult> EnsureAsync(DataLocation location, bool reset, TimeProvider? time = null,
        string? localAppData = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(location);
        var dir = Path.GetFullPath(location.DataDir);
        if (SamePath(dir, RealDefaultDir(localAppData)))
            throw new DemoGuardException(Loc.Format("Demo.Error.RealFolder", dir));

        var (exists, contacts, flagged) = await InspectAsync(dir, ct);
        if (exists && contacts > 0 && !flagged)
            throw new DemoGuardException(Loc.Format("Demo.Error.NotFlagged", dir));

        // Nothing to reset in a folder without contacts: that is a plain first generation.
        if (reset && (!exists || contacts == 0)) reset = false;

        if (reset)
        {
            // contacts > 0 implies the database flag (checked above); the marker file is the second, independent signal.
            if (!File.Exists(Path.Combine(dir, MarkerFile)))
                throw new DemoGuardException(Loc.Format("Demo.Error.NoMarker", dir, MarkerFile));
        }

        if (!reset && (!exists || contacts == 0))
        {
            // Flag first: a generation that is interrupted must not leave contacts without the demo flag.
            await SetFlagAsync(dir, ct);
        }

        var result = await DemoDataGenerator.EnsureDemoDataAsync(dir, reset, time, ct);
        await SetFlagAsync(dir, ct);
        return result;
    }

    /// <summary>True when the database of the folder carries the demo flag (false when there is no database yet).</summary>
    public static async Task<bool> IsFlaggedAsync(string dataDir, CancellationToken ct = default) =>
        (await InspectAsync(Path.GetFullPath(dataDir), ct)).Flagged;

    private static async Task SetFlagAsync(string dir, CancellationToken ct)
    {
        var db = RegardDatabase.Open(dir);
        await MetaStore.SetAsync(db, MetaKey, "1", ct);
    }

    /// <summary>Looks into the database without migrating it. An unreadable file counts as "has contacts, no flag".</summary>
    private static async Task<(bool Exists, long Contacts, bool Flagged)> InspectAsync(string dir, CancellationToken ct)
    {
        var path = Path.Combine(dir, RegardDatabase.DatabaseFileName);
        if (!File.Exists(path) || new FileInfo(path).Length == 0) return (false, 0, false);
        try
        {
            var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString();
            await using var conn = new SqliteConnection(cs);
            await conn.OpenAsync(ct);
            var contacts = await conn.CountAsync("SELECT COUNT(*) FROM contact");
            var hasMeta = await conn.CountAsync("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='meta'") > 0;
            var flagged = hasMeta && await MetaStore.GetAsync(conn, MetaKey, ct) == "1";
            return (true, contacts, flagged);
        }
        catch (SqliteException)
        {
            return (true, long.MaxValue, false);
        }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
