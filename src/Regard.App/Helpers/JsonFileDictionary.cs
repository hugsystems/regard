using System.Collections;
using System.Text.Json;

namespace Regard.App.Helpers;

/// <summary>
/// Dictionary that is saved to a JSON file on every change. WinUIEx needs such a storage for the window position and size of an
/// unpackaged app. Reading is forgiving: a missing or damaged file gives an empty dictionary.
/// </summary>
public sealed class JsonFileDictionary : IDictionary<string, object>
{
    private readonly string _path;
    private readonly Dictionary<string, object> _items = new(StringComparer.Ordinal);

    public JsonFileDictionary(string path)
    {
        _path = path;
        try
        {
            if (!File.Exists(path)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                object? value = p.Value.ValueKind switch
                {
                    JsonValueKind.String => p.Value.GetString(),
                    JsonValueKind.Number => p.Value.TryGetInt64(out var l) ? l : p.Value.GetDouble(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => null,
                };
                if (value is not null) _items[p.Name] = value;
            }
        }
        catch (Exception) { _items.Clear(); }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_items, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception) { /* window position is a convenience, never an error */ }
    }

    public object this[string key] { get => _items[key]; set { _items[key] = value; Save(); } }
    public ICollection<string> Keys => _items.Keys;
    public ICollection<object> Values => _items.Values;
    public int Count => _items.Count;
    public bool IsReadOnly => false;
    public void Add(string key, object value) { _items.Add(key, value); Save(); }
    public void Add(KeyValuePair<string, object> item) => Add(item.Key, item.Value);
    public void Clear() { _items.Clear(); Save(); }
    public bool Contains(KeyValuePair<string, object> item) => _items.Contains(item);
    public bool ContainsKey(string key) => _items.ContainsKey(key);
    public void CopyTo(KeyValuePair<string, object>[] array, int arrayIndex) => ((ICollection<KeyValuePair<string, object>>)_items).CopyTo(array, arrayIndex);
    public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => _items.GetEnumerator();
    public bool Remove(string key) { var r = _items.Remove(key); if (r) Save(); return r; }
    public bool Remove(KeyValuePair<string, object> item) => Remove(item.Key);
    public bool TryGetValue(string key, out object value) => _items.TryGetValue(key, out value!);
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
