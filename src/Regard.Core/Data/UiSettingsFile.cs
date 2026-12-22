using System.Text.Json;
using System.Text.Json.Nodes;

namespace Regard.Core.Data;

/// <summary>
/// The small memory of the window that is not business data, <c>&lt;data&gt;\ui-settings.json</c> (first-start hint, language). The app owns the
/// file (<c>UiPrefs</c>); this class is the one place that knows where the <b>language</b> is in it, so that the window, the command line
/// (<c>settings language</c>) and the start-up code all read and write the same value with the same code. Other keys are left alone, a
/// missing or damaged file reads as "no setting", and a write never throws away what the window stored.
/// </summary>
public static class UiSettingsFile
{
    public const string FileName = "ui-settings.json";
    public const string LanguageKey = "Language";   // the property name the window writes

    public static string PathIn(string dataDir) => Path.Combine(Path.GetFullPath(dataDir), FileName);

    /// <summary>The stored language text ("system", "en", "de"), or null.</summary>
    public static string? ReadLanguage(string dataDir)
    {
        try
        {
            var path = PathIn(dataDir);
            if (!File.Exists(path)) return null;
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject root) return null;
            foreach (var p in root)
                if (string.Equals(p.Key, LanguageKey, StringComparison.OrdinalIgnoreCase) && p.Value is JsonValue v && v.TryGetValue<string>(out var s))
                    return s;
            return null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Stores the language text and keeps every other key of the file.</summary>
    public static void WriteLanguage(string dataDir, string value)
    {
        var path = PathIn(dataDir);
        JsonObject root;
        try { root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject() : new JsonObject(); }
        catch (Exception ex) when (ex is JsonException or IOException) { root = new JsonObject(); }

        var existing = root.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, LanguageKey, StringComparison.OrdinalIgnoreCase)) ?? LanguageKey;
        root[existing] = value;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
        }
        finally { try { File.Delete(temp); } catch (IOException) { } }
    }
}
