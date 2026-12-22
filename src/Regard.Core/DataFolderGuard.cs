using Microsoft.Data.Sqlite;
using Regard.Core.Data;
using Regard.Localization;

namespace Regard.Core;

/// <summary>What a folder looks like from Regard's point of view.</summary>
public enum DataFolderState
{
    /// <summary>The folder does not exist.</summary>
    Missing,
    /// <summary>It exists and holds nothing that matters (empty, or only Regard's own <c>logs</c>, <c>.tmp</c> and an empty <c>attachments</c> folder).</summary>
    Empty,
    /// <summary>It holds <c>regard.db</c> with the Regard schema.</summary>
    Regard,
    /// <summary>It holds something else: other files, or a <c>regard.db</c> that is not a Regard database.</summary>
    Foreign,
}

/// <summary>Where the data folder of this run comes from.</summary>
public enum DataFolderSource { Default, Environment, Explicit, Demo }

/// <param name="Location">The resolved location.</param>
/// <param name="State">What is in the folder.</param>
/// <param name="Source">Explicit option (<c>--data-dir</c>), environment variable or the default folder.</param>
/// <param name="Problem">Null when Regard may use the folder as it is; otherwise a sentence in the current language ("There is no Regard data in the folder …").
/// A caller may still go on when <see cref="CanCreate"/> is true and the user agreed to create a new data folder.</param>
/// <param name="CanCreate">True when a new data folder may be created there (the folder is missing or empty or holds foreign files but no <c>regard.db</c>).</param>
public sealed record DataFolderCheck(DataLocation Location, DataFolderState State, DataFolderSource Source, string? Problem, bool CanCreate)
{
    public bool IsOk => Problem == null;
}

/// <summary>
/// Protects against a typo in a data folder that was chosen on purpose (<c>--data-dir</c>, <c>REGARD_DATA_DIR</c>): such a folder must
/// already hold Regard data, otherwise the program would silently create an empty database there (a scheduled backup would then "succeed"
/// on nothing). The default folder is created on the first start. Demo mode has its own protection (<see cref="DemoGuard"/>).
/// </summary>
public static class DataFolderGuard
{
    private static readonly string[] OwnNames = ["logs", BackupServiceTemp, "attachments", DemoGuard.MarkerFile, SettingsFile.FileName, UiSettingsFile.FileName];
    private const string BackupServiceTemp = ".tmp";

    /// <summary>Looks at a folder without changing anything.</summary>
    public static DataFolderState Inspect(string dataDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDir);
        var dir = Path.GetFullPath(dataDir);
        if (File.Exists(dir)) return DataFolderState.Foreign;
        if (!Directory.Exists(dir)) return DataFolderState.Missing;

        var db = Path.Combine(dir, RegardDatabase.DatabaseFileName);
        if (File.Exists(db) && new FileInfo(db).Length > 0)
            return IsRegardDatabase(db) ? DataFolderState.Regard : DataFolderState.Foreign;

        foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
        {
            var name = Path.GetFileName(entry);
            if (name.Equals(RegardDatabase.DatabaseFileName, StringComparison.OrdinalIgnoreCase)) continue; // zero-length file
            if (!OwnNames.Contains(name, StringComparer.OrdinalIgnoreCase)) return DataFolderState.Foreign;
            if (name.Equals("attachments", StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(entry) && Directory.EnumerateFileSystemEntries(entry).Any()) return DataFolderState.Foreign;
        }
        return DataFolderState.Empty;
    }

    /// <summary>True when the folder holds <c>regard.db</c> with the tables of a Regard database (read-only look, no migration).</summary>
    public static bool IsRegardData(string dataDir) => Inspect(dataDir) == DataFolderState.Regard;

    private static bool IsRegardDatabase(string dbPath)
    {
        try
        {
            var cs = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
            using var conn = new SqliteConnection(cs);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('contact','activity','status','history','note')";
            return Convert.ToInt64(cmd.ExecuteScalar()) == 5;
        }
        catch (SqliteException) { return false; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Resolves the data folder like <see cref="DataLocation.Resolve"/> and checks a folder that was chosen on purpose.
    /// </summary>
    /// <param name="create">The user asked for a new data folder (<c>--create</c>, "Neu anlegen"): a missing or empty folder is fine then.</param>
    public static DataFolderCheck Check(bool demo, string? explicitDataDir = null, bool create = false, Func<string, string?>? getEnv = null,
        string? localAppData = null)
    {
        getEnv ??= Environment.GetEnvironmentVariable;
        var location = DataLocation.Resolve(demo, getEnv, localAppData, explicitDataDir);
        var source = !string.IsNullOrWhiteSpace(explicitDataDir) ? DataFolderSource.Explicit
            : !string.IsNullOrWhiteSpace(getEnv(DataLocation.EnvVariable)) ? DataFolderSource.Environment
            : demo ? DataFolderSource.Demo : DataFolderSource.Default;

        if (demo || source == DataFolderSource.Default)
            return new DataFolderCheck(location, Inspect(location.DataDir), source, null, true);

        var dir = Path.GetFullPath(location.DataDir);
        var state = Inspect(dir);
        var origin = source == DataFolderSource.Environment ? Loc.Format("Data.Error.Origin", DataLocation.EnvVariable) : "";
        var hasForeignDb = state == DataFolderState.Foreign && File.Exists(Path.Combine(dir, RegardDatabase.DatabaseFileName));
        var canCreate = state is DataFolderState.Missing or DataFolderState.Empty || (state == DataFolderState.Foreign && !hasForeignDb && Directory.Exists(dir));

        string? problem = null;
        if (state == DataFolderState.Regard) problem = null;
        else if (File.Exists(dir)) problem = Loc.Format("Data.Error.IsFile", origin, dir);
        else if (hasForeignDb) problem = Loc.Format("Data.Error.ForeignDb", RegardDatabase.DatabaseFileName, dir, origin);
        else if (state == DataFolderState.Missing) problem = create ? null : Loc.Format("Data.Error.Missing", origin, dir);
        else if (!create) problem = Loc.Format("Data.Error.NoRegardData", dir, origin);
        return new DataFolderCheck(location, state, source, problem, canCreate);
    }
}
