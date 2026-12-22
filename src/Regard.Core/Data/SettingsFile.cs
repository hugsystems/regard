using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Regard.Core.Data;

/// <summary>
/// Settings of this PC and this data folder in <c>&lt;data&gt;\settings.json</c>: the automatic backup (the window's own memory, including the language, is <see cref="UiSettingsFile"/>). They are not in
/// the database on purpose: a restore replaces the database (and the settings in it), but never the settings of the PC, so restoring
/// an old backup cannot silently point the automatic backup somewhere else or switch it off. The file is flat JSON (<c>"key": "value"</c>),
/// written atomically (temp file, then replace) and guarded across processes by a named mutex, because the app and
/// <c>backup auto run</c> may write at the same time. A damaged file reads as empty (it is never thrown at the user).
/// </summary>
public sealed class SettingsFile
{
    public const string FileName = "settings.json";

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly string _path;
    private readonly string _mutexName;

    public SettingsFile(string dataDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDir);
        _path = Path.Combine(Path.GetFullPath(dataDir), FileName);
        _mutexName = @"Local\Regard.Settings." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_path.ToLowerInvariant())))[..24];
    }

    public string FilePath => _path;

    /// <summary>The value of a key, or null.</summary>
    public string? Get(string key) => ReadAll().TryGetValue(key, out var v) ? v : null;

    /// <summary>Sets a value (null removes the key). The other keys stay as they are.</summary>
    public void Set(string key, string? value) => Update(d => { if (value == null) d.Remove(key); else d[key] = value; });

    /// <summary>Applies several changes in one locked read-modify-write.</summary>
    public void Update(Action<Dictionary<string, string>> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        using var guard = Lock();
        var data = ReadAll();
        change(data);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(data.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value), Pretty), new UTF8Encoding(false));
            if (File.Exists(_path)) File.Replace(temp, _path, null);
            else File.Move(temp, _path);
        }
        finally { try { File.Delete(temp); } catch (IOException) { } }
    }

    private Dictionary<string, string> ReadAll()
    {
        try
        {
            if (!File.Exists(_path)) return new(StringComparer.Ordinal);
            using var doc = JsonDocument.Parse(File.ReadAllText(_path, Encoding.UTF8));
            var data = new Dictionary<string, string>(StringComparer.Ordinal);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var p in doc.RootElement.EnumerateObject())
                    data[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.ToString();
            return data;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return new(StringComparer.Ordinal); }
    }

    private IDisposable Lock()
    {
        var mutex = new Mutex(false, _mutexName);
        try { if (!mutex.WaitOne(TimeSpan.FromSeconds(10))) throw new IOException("settings.json is locked by another Regard process."); }
        catch (AbandonedMutexException) { /* the other process died while holding it: the file is written atomically, so it is consistent */ }
        return new Releaser(mutex);
    }

    private sealed class Releaser(Mutex mutex) : IDisposable
    {
        public void Dispose() { try { mutex.ReleaseMutex(); } finally { mutex.Dispose(); } }
    }
}
