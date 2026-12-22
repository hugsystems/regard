using Microsoft.Data.Sqlite;
using Regard.Core.Data;
using Regard.Core.Models;

namespace Regard.Core.Services;

/// <summary>
/// The labels (kinds) of phone numbers, email addresses and addresses: the built-in ones and the ones the user made. Phones, emails and addresses
/// store the <see cref="LabelEntry.Key"/> ("business", "mobile", "custom-7"), so renaming or reordering a label never touches contact data.
/// Built-in labels can be renamed and hidden but not deleted; a user label can be deleted while nothing uses it. Each category has one default,
/// which a new row starts with.
/// </summary>
public sealed class LabelService
{
    public const int MaxLabelLength = 40;

    private readonly RegardDatabase _db;

    public LabelService(RegardDatabase db) => _db = db;

    private const string Columns = "id,category,key,label,builtin_key,sort,hidden,is_default";

    private static LabelEntry Read(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), Category = r.GetString(1), Key = r.GetString(2), Label = r.GetString(3), BuiltinKey = r.Str(4),
        Sort = r.GetInt32(5), Hidden = r.GetInt32(6) != 0, IsDefault = r.GetInt32(7) != 0,
    };

    private static string Category(string? category) =>
        LabelCategories.Parse(category) ?? throw RegardValidationException.Of("Label.Error.Category", category ?? "");

    private static async Task<List<LabelEntry>> LoadAsync(SqliteConnection conn, string? category, CancellationToken ct)
    {
        var list = new List<LabelEntry>();
        await using var cmd = category == null
            ? conn.Cmd($"SELECT {Columns} FROM labels ORDER BY category, sort, id")
            : conn.Cmd($"SELECT {Columns} FROM labels WHERE category=@c ORDER BY sort, id", ("c", category));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(Read(r));
        // phone, email, address (not alphabetical); within a category the order the user chose
        return category != null ? list : list.OrderBy(l => Array.IndexOf(LabelCategories.All, l.Category)).ThenBy(l => l.Sort).ThenBy(l => l.Id).ToList();
    }

    /// <summary>The labels of one category (all categories when <paramref name="category"/> is null) in the order the user chose, hidden ones included.</summary>
    public async Task<List<LabelEntry>> ListAsync(string? category = null, CancellationToken ct = default)
    {
        var c = category == null ? null : Category(category);
        await using var conn = await _db.OpenConnectionAsync(ct);
        return await LoadAsync(conn, c, ct);
    }

    /// <summary>Like <see cref="ListAsync"/> with the number of rows that use each label (contacts in the recycle bin count).</summary>
    public async Task<List<LabelUsage>> ListWithUsageAsync(string? category = null, CancellationToken ct = default)
    {
        var c = category == null ? null : Category(category);
        await using var conn = await _db.OpenConnectionAsync(ct);
        var list = await LoadAsync(conn, c, ct);
        var usage = new List<LabelUsage>();
        foreach (var l in list) usage.Add(new LabelUsage(l, await UseCountAsync(conn, l.Category, l.Key)));
        return usage;
    }

    private static async Task<int> UseCountAsync(SqliteConnection conn, string category, string key) =>
        (int)await conn.CountAsync($"SELECT COUNT(*) FROM {Table(category)} WHERE kind=@k", ("k", key));

    private static string Table(string category) => category switch
    {
        LabelCategories.Phone => "phone",
        LabelCategories.Email => "email",
        _ => "address",
    };

    /// <summary>What the editors need: the visible labels per category, the defaults and the texts for every key.</summary>
    public async Task<LabelCatalog> LoadCatalogAsync(CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        return new LabelCatalog(await LoadAsync(conn, null, ct));
    }

    /// <summary>The text of every label by (category, key); used when a contact is read.</summary>
    internal static async Task<Dictionary<(string Category, string Key), string>> DisplayMapAsync(SqliteConnection conn, CancellationToken ct = default)
    {
        var map = new Dictionary<(string, string), string>();
        foreach (var l in await LoadAsync(conn, null, ct)) map[(l.Category, l.Key)] = l.DisplayLabel;
        return map;
    }

    public async Task<string> DefaultKeyAsync(string category, CancellationToken ct = default) =>
        (await LoadCatalogAsync(ct)).DefaultKey(Category(category));

    /// <summary>The key a person means by <paramref name="text"/> (a key, the name, or the English or German word of a built-in label), or null.</summary>
    public async Task<string?> ResolveAsync(string category, string? text, CancellationToken ct = default)
    {
        var c = Category(category);
        await using var conn = await _db.OpenConnectionAsync(ct);
        return Resolve(await LoadAsync(conn, c, ct), text)?.Key;
    }

    internal static LabelEntry? Resolve(IReadOnlyList<LabelEntry> labels, string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return null;
        bool Same(string? other) => string.Equals(other, t, StringComparison.OrdinalIgnoreCase);
        return labels.FirstOrDefault(l => Same(l.Key))
            ?? labels.FirstOrDefault(l => Same(l.Label) || Same(l.DisplayLabel))
            ?? labels.FirstOrDefault(l => l.IsBuiltin && LabelNames.Words(l.Category, l.BuiltinKey!).Any(Same));
    }

    /// <summary>The existing label for <paramref name="text"/> or a new one (typing a new label in the editor).</summary>
    public async Task<LabelEntry> GetOrCreateAsync(string category, string text, CancellationToken ct = default)
    {
        var c = Category(category);
        await using (var conn = await _db.OpenConnectionAsync(ct))
            if (Resolve(await LoadAsync(conn, c, ct), text) is { } existing) return existing;
        return await AddAsync(c, text, ct);
    }

    private static string CleanName(string? label)
    {
        var name = (label ?? "").Trim();
        if (name.Length == 0) throw RegardValidationException.Of("Label.Error.Empty");
        if (name.Length > MaxLabelLength) throw RegardValidationException.Of("Label.Error.TooLong", MaxLabelLength);
        return name;
    }

    private static void EnsureUnique(IEnumerable<LabelEntry> labels, string name, string? exceptKey)
    {
        foreach (var l in labels.Where(l => l.Key != exceptKey))
        {
            if (string.Equals(l.Label, name, StringComparison.OrdinalIgnoreCase) || string.Equals(l.DisplayLabel, name, StringComparison.OrdinalIgnoreCase)
                || (l.IsBuiltin && LabelNames.Words(l.Category, l.BuiltinKey!).Any(w => string.Equals(w, name, StringComparison.OrdinalIgnoreCase))))
                throw RegardValidationException.Of("Label.Error.Exists", name);
        }
    }

    /// <summary>Creates a label at the end of the list of its category. Names are unique per category (also against the words of the built-in labels).</summary>
    public async Task<LabelEntry> AddAsync(string category, string label, CancellationToken ct = default)
    {
        var c = Category(category);
        var name = CleanName(label);
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        var all = await LoadAsync(conn, c, ct);
        EnsureUnique(all, name, null);
        var id = await conn.InsertAsync("INSERT INTO labels(category,key,label,builtin_key,sort,hidden,is_default) VALUES(@c,@tmp,@l,NULL,@s,0,0)",
            ("c", c), ("tmp", "tmp-" + Guid.NewGuid().ToString("N")), ("l", name), ("s", all.Select(l => l.Sort).DefaultIfEmpty(0).Max() + 1));
        // the key is made from the row id: unique, and never reused because ids are not (AUTOINCREMENT)
        await conn.ExecAsync("UPDATE labels SET key=@k WHERE id=@id", ("k", "custom-" + id), ("id", id));
        await tx.CommitAsync(ct);
        return (await ListAsync(c, ct)).Single(l => l.Id == id);
    }

    private static LabelEntry Find(List<LabelEntry> all, string key) =>
        all.FirstOrDefault(l => string.Equals(l.Key, key, StringComparison.OrdinalIgnoreCase)) ?? throw RegardValidationException.Missing("Label.Error.NotFound", key);

    /// <summary>Changes the name of a label (a built-in one too). The key stays, so the contacts keep pointing at it.</summary>
    public async Task<LabelEntry> RenameAsync(string category, string key, string newLabel, CancellationToken ct = default)
    {
        var c = Category(category);
        var name = CleanName(newLabel);
        await using var conn = await _db.OpenConnectionAsync(ct);
        var all = await LoadAsync(conn, c, ct);
        var entry = Find(all, key);
        EnsureUnique(all, name, entry.Key);
        await conn.ExecAsync("UPDATE labels SET label=@l WHERE id=@id", ("l", name), ("id", entry.Id));
        entry.Label = name;
        return entry;
    }

    /// <summary>Moves a label to <paramref name="position"/> (1 = first) in its category; a number beyond the end means the end.</summary>
    public async Task MoveAsync(string category, string key, int position, CancellationToken ct = default)
    {
        var c = Category(category);
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        var all = await LoadAsync(conn, c, ct);
        var entry = Find(all, key);
        all.Remove(entry);
        all.Insert(Math.Clamp(position - 1, 0, all.Count), entry);
        for (var i = 0; i < all.Count; i++)
            await conn.ExecAsync("UPDATE labels SET sort=@s WHERE id=@id", ("s", i + 1), ("id", all[i].Id));
        await tx.CommitAsync(ct);
    }

    /// <summary>Hides a label from the pickers (or shows it again). Contacts that have it keep it. Neither the default nor the last visible label can be hidden.</summary>
    public async Task SetHiddenAsync(string category, string key, bool hidden, CancellationToken ct = default)
    {
        var c = Category(category);
        await using var conn = await _db.OpenConnectionAsync(ct);
        var all = await LoadAsync(conn, c, ct);
        var entry = Find(all, key);
        if (hidden && !entry.Hidden)
        {
            if (entry.IsDefault) throw RegardValidationException.Of("Label.Error.HideDefault", entry.DisplayLabel);
            if (all.Count(l => !l.Hidden) <= 1) throw RegardValidationException.Of("Label.Error.DeleteDefault", entry.DisplayLabel);
        }
        await conn.ExecAsync("UPDATE labels SET hidden=@h WHERE id=@id", ("h", hidden ? 1 : 0), ("id", entry.Id));
    }

    /// <summary>Deletes a label of the user that no phone number, email address or address uses. Anything else: hide it instead.</summary>
    public async Task DeleteAsync(string category, string key, CancellationToken ct = default)
    {
        var c = Category(category);
        await using var conn = await _db.OpenConnectionAsync(ct);
        var all = await LoadAsync(conn, c, ct);
        var entry = Find(all, key);
        if (entry.IsBuiltin) throw RegardValidationException.Of("Label.Error.BuiltinDelete", entry.DisplayLabel);
        if (entry.IsDefault) throw RegardValidationException.Of("Label.Error.DeleteDefault", entry.DisplayLabel);
        var uses = await UseCountAsync(conn, c, entry.Key);
        if (uses > 0) throw RegardValidationException.Of("Label.Error.InUse", entry.DisplayLabel, uses);
        await conn.ExecAsync("DELETE FROM labels WHERE id=@id", ("id", entry.Id));
    }

    /// <summary>Makes a label the one a new row starts with. It must be visible.</summary>
    public async Task SetDefaultAsync(string category, string key, CancellationToken ct = default)
    {
        var c = Category(category);
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        var all = await LoadAsync(conn, c, ct);
        var entry = Find(all, key);
        if (entry.Hidden) throw RegardValidationException.Of("Label.Error.DefaultHidden", entry.DisplayLabel);
        await conn.ExecAsync("UPDATE labels SET is_default=0 WHERE category=@c", ("c", c));
        await conn.ExecAsync("UPDATE labels SET is_default=1 WHERE id=@id", ("id", entry.Id));
        await tx.CommitAsync(ct);
    }
}

/// <summary>
/// A snapshot of the labels for the forms: the visible labels of each category in order, the default key and the text of every key.
/// </summary>
public sealed class LabelCatalog
{
    private readonly List<LabelEntry> _all;

    public LabelCatalog(IEnumerable<LabelEntry> labels) => _all = labels.OrderBy(l => l.Category, StringComparer.Ordinal).ThenBy(l => l.Sort).ThenBy(l => l.Id).ToList();

    /// <summary>The built-in labels with the defaults of a new database (tests and screens that run without a database).</summary>
    public static LabelCatalog BuiltIn()
    {
        var list = new List<LabelEntry>();
        foreach (var category in LabelCategories.All)
        {
            var sort = 0;
            foreach (var key in LabelCategories.BuiltinKeys(category))
                list.Add(new LabelEntry
                {
                    Id = list.Count + 1, Category = category, Key = key, BuiltinKey = key, Sort = ++sort, IsDefault = key == "business",
                    Label = Regard.Localization.Loc.Get(LabelCategories.WordPrefix(category) + key, System.Globalization.CultureInfo.GetCultureInfo("en")),
                });
        }
        return new LabelCatalog(list);
    }

    public IReadOnlyList<LabelEntry> All(string category) => _all.Where(l => l.Category == category).ToList();

    /// <summary>The labels the pickers offer: the visible ones in the chosen order.</summary>
    public IReadOnlyList<LabelEntry> Visible(string category) => _all.Where(l => l.Category == category && !l.Hidden).ToList();

    /// <summary>The key a new row starts with: the default of the category, else the first visible label, else "business".</summary>
    public string DefaultKey(string category) =>
        _all.FirstOrDefault(l => l.Category == category && l.IsDefault && !l.Hidden)?.Key
        ?? _all.FirstOrDefault(l => l.Category == category && !l.Hidden)?.Key
        ?? "business";

    /// <summary>The text for a stored key: the label, or the key itself when it is unknown (old data).</summary>
    public string Display(string category, string? key)
    {
        if (string.IsNullOrEmpty(key)) return "";
        return _all.FirstOrDefault(l => l.Category == category && l.Key == key)?.DisplayLabel ?? key;
    }
}
