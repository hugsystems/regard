using System.Text.Json;

namespace Regard.Updates;

/// <summary>What the user decided about updates. Own file (<c>updates.json</c> in the data folder, next to settings.json).</summary>
public sealed record UpdatePreferences
{
    /// <summary>Look for updates when the app starts, at most once per day. On by default.</summary>
    public bool AutoCheck { get; init; } = true;
    /// <summary>When the last successful check happened (UTC). Drives the "at most once per day" rule.</summary>
    public DateTimeOffset? LastCheckUtc { get; init; }
    /// <summary>Version of the last update found by a check (for the status line).</summary>
    public string? LastFoundVersion { get; init; }
    /// <summary>
    /// Download a found update in the background and install it when Regard starts the next time, without asking. Off by default: then the user is
    /// asked (release notes, "Install", "Remind me later", "Skip this version"). A critical release always asks.
    /// </summary>
    public bool AutoInstall { get; init; }
    /// <summary>Version the user chose "Skip this version" for. A newer version asks again; a critical release is never skipped.</summary>
    public string? SkippedVersion { get; init; }
    /// <summary>"Remind me later": an automatic check does not ask before this moment.</summary>
    public DateTimeOffset? RemindAfter { get; init; }
    /// <summary>The version that ran at the last start. When it differs from the running one the next start says "Regard was updated" once.</summary>
    public string? LastSeenVersion { get; init; }
}

public sealed class UpdatePreferencesStore
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    private readonly string _path;

    public UpdatePreferencesStore(string path) => _path = path;

    /// <summary>The file for a data folder: <c>&lt;dataDir&gt;\updates.json</c>.</summary>
    public static UpdatePreferencesStore ForDataDir(string dataDir) => new(Path.Combine(dataDir, "updates.json"));

    public UpdatePreferences Load()
    {
        try { return File.Exists(_path) ? JsonSerializer.Deserialize<UpdatePreferences>(File.ReadAllText(_path), Json) ?? new() : new(); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }

    public void Save(UpdatePreferences preferences)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(preferences, Json));
        File.Move(temp, _path, true);
    }

    public UpdatePreferences Update(Func<UpdatePreferences, UpdatePreferences> change)
    {
        var next = change(Load());
        Save(next);
        return next;
    }
}

/// <summary>An update that was found: the version, the notes of every version in between, and the handle the client needs to install it.</summary>
public sealed record UpdateOffer(string CurrentVersion, string Version, IReadOnlyList<ReleaseNote> Notes, bool Critical, object Handle);

public sealed record ReleaseNote(string Version, string Markdown);

public static class UpdatePolicy
{
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    /// <summary>How long "Remind me later" is quiet.</summary>
    public static readonly TimeSpan RemindDelay = TimeSpan.FromHours(24);

    /// <summary>
    /// Does an automatic check bother the user with this offer? A manual check always shows it. "Skip this version" holds until a newer version
    /// comes, except for a critical release, which cannot be skipped. "Remind me later" holds for 24 hours.
    /// </summary>
    public static bool ShouldShow(UpdateOffer offer, UpdatePreferences preferences, DateTimeOffset now, bool manual)
    {
        if (manual) return true;
        if (!offer.Critical && string.Equals(preferences.SkippedVersion, offer.Version, StringComparison.OrdinalIgnoreCase)) return false;
        if (preferences.RemindAfter is { } until && now < until) return false;
        return true;
    }

    public static UpdatePreferences Skip(UpdatePreferences p, UpdateOffer offer) =>
        offer.Critical ? p : p with { SkippedVersion = offer.Version, RemindAfter = null };

    public static UpdatePreferences Remind(UpdatePreferences p, DateTimeOffset now) => p with { RemindAfter = now + RemindDelay };

    /// <summary>Does the automatic check at start run now? Only when enabled and the last successful check is a day old or missing.</summary>
    public static bool IsCheckDue(UpdatePreferences preferences, DateTimeOffset now) =>
        preferences.AutoCheck && (preferences.LastCheckUtc is not { } last || now - last >= CheckInterval || last > now);

    /// <summary>Compares x.y.z numerically; text after a dash (pre-release) is ignored.</summary>
    public static int CompareVersions(string a, string b) => Parse(a).CompareTo(Parse(b));

    private static Version Parse(string v)
    {
        var core = v.Split('-', '+')[0];
        return Version.TryParse(core, out var parsed) ? parsed : new Version(0, 0);
    }
}
