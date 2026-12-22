namespace Regard.Core;

/// <summary>Resolves where Regard keeps its data: env REGARD_DATA_DIR, else demo folder, else the real folder.</summary>
public sealed record DataLocation(string DataDir, bool IsDemo)
{
    public const string EnvVariable = "REGARD_DATA_DIR";

    public string DatabasePath => Path.Combine(DataDir, "regard.db");
    public string AttachmentsDir => Path.Combine(DataDir, "attachments");
    public string LogsDir => Path.Combine(DataDir, "logs");

    /// <summary>An explicit data folder (for example the CLI option <c>--data-dir</c>); no environment lookup.</summary>
    public static DataLocation FromDirectory(string dataDir, bool demo = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDir);
        return new DataLocation(dataDir, demo);
    }

    /// <summary>
    /// Priority: <paramref name="explicitDataDir"/> (CLI/GUI option) &gt; env REGARD_DATA_DIR &gt; demo folder &gt; real folder.
    /// </summary>
    public static DataLocation Resolve(bool demo, Func<string, string?>? getEnv = null, string? localAppData = null, string? explicitDataDir = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitDataDir)) return new DataLocation(explicitDataDir, demo);
        getEnv ??= Environment.GetEnvironmentVariable;
        var fromEnv = getEnv(EnvVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv))
            return new DataLocation(fromEnv, demo);

        localAppData ??= Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var root = Path.Combine(localAppData, "Regard");
        return new DataLocation(demo ? Path.Combine(root, "Demo") : root, demo);
    }
}
