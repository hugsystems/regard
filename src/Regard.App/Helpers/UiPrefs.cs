using System.Text.Json;

namespace Regard.App.Helpers;

/// <summary>
/// Small memory of the app that is not business data: whether the first-start hint was dismissed. Lives in <c>ui-settings.json</c> in the
/// data folder. Reading is forgiving (a missing or damaged file gives defaults), writing never throws (it is a convenience). With a null path
/// it only lives in memory (tests). The backup settings are not here: they belong to Core (<c>AutoBackupService</c>).
/// </summary>
public sealed class UiPrefs
{
    private readonly string? _path;
    private readonly object _lock = new();

    private sealed class Data
    {
        public DateTimeOffset? FirstSeenAt { get; set; }
        public bool FirstStartDismissed { get; set; }
        public string? Language { get; set; }
    }

    private Data _data = new();

    public UiPrefs(string? path)
    {
        _path = path;
        if (path is null) return;
        try
        {
            if (File.Exists(path)) _data = JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) ?? new Data();
        }
        catch (Exception) { _data = new Data(); }
    }

    /// <summary>Raised after every change (the notice bars refresh).</summary>
    public event Action? Changed;

    public bool FirstStartDismissed => _data.FirstStartDismissed;
    public DateTimeOffset? FirstSeenAt => _data.FirstSeenAt;

    /// <summary>The language chosen in the settings: "system" (default), "en" or "de". Takes effect at the next start.</summary>
    public string Language => L10n.Normalize(_data.Language);

    /// <summary>The language setting in a prefs file without creating a <see cref="UiPrefs"/> (needed at start, before the services exist); "system" when unreadable.</summary>
    public static string ReadLanguage(string path)
    {
        try { return File.Exists(path) ? L10n.Normalize(JsonSerializer.Deserialize<Data>(File.ReadAllText(path))?.Language) : L10n.FollowSystem; }
        catch (Exception) { return L10n.FollowSystem; }
    }

    public void SetLanguage(string? setting) => Update(d => d.Language = L10n.Normalize(setting));

    /// <summary>Remembers the very first start.</summary>
    public void EnsureFirstSeen(DateTimeOffset now)
    {
        if (_data.FirstSeenAt is not null) return;
        Update(d => d.FirstSeenAt = now);
    }

    public void DismissFirstStart() => Update(d => d.FirstStartDismissed = true);

    private void Update(Action<Data> change)
    {
        lock (_lock)
        {
            change(_data);
            if (_path is not null)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                    File.WriteAllText(_path, JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch (Exception) { /* a memory aid, never an error */ }
            }
        }
        Changed?.Invoke();
    }
}
