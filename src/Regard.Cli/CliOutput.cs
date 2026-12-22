using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Regard.Localization;

namespace Regard.Cli;

/// <summary>Human formatting (aligned tables, German dates) and the stable JSON shape (camelCase, enums as text).</summary>
public static class CliOutput
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        WriteIndented = false,
    };

    public const string Dash = "–";
    private const int MaxColumnWidth = 48;

    public static string ToJson(object? value) => JsonSerializer.Serialize(value, JsonOptions);

    /// <summary>The JSON spelling of an enum value (camelCase), for dictionary keys and text fields.</summary>
    public static string CamelCase<T>(T value) where T : struct, Enum => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    public static string Text(string? s) => string.IsNullOrWhiteSpace(s) ? Dash : s.Trim();

    public static string DateTime(DateTimeOffset? d) => d is { } v ? v.ToString(Loc.Get("Format.DateTime"), CultureInfo.InvariantCulture) : Dash;

    public static string Date(DateTimeOffset? d) => d is { } v ? v.ToString(Loc.Get("Format.Date"), CultureInfo.InvariantCulture) : Dash;

    /// <summary>All-day items show the date only.</summary>
    public static string When(DateTimeOffset start, bool allDay) => allDay ? Date(start) : DateTime(start);

    public static string OneLine(string? s, int max = MaxColumnWidth)
    {
        if (string.IsNullOrWhiteSpace(s)) return Dash;
        var t = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return t.Length <= max ? t : t[..(max - 1)] + "…";
    }

    public static string Bytes(long size) => size switch
    {
        < 1024 => $"{size} B",
        < 1024 * 1024 => (size / 1024.0).ToString("0.#", Loc.Culture) + " KB",
        _ => (size / 1024.0 / 1024.0).ToString("0.#", Loc.Culture) + " MB",
    };

    /// <summary>Aligned table with a header line; cells are cut at 48 characters.</summary>
    public static void Table(TextWriter w, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows)
    {
        var data = rows.Select(r => r.Select(c => OneLine(c)).ToArray()).ToList();
        var widths = headers.Select((h, i) => Math.Max(h.Length, data.Count == 0 ? 0 : data.Max(r => r[i].Length))).ToArray();
        var line = new StringBuilder();
        void Row(IReadOnlyList<string> cells)
        {
            line.Clear();
            for (var i = 0; i < cells.Count; i++)
            {
                if (i > 0) line.Append("  ");
                line.Append(i == cells.Count - 1 ? cells[i] : cells[i].PadRight(widths[i]));
            }
            w.WriteLine(line.ToString().TrimEnd());
        }
        Row(headers);
        w.WriteLine(string.Join("  ", widths.Select(n => new string('-', n))));
        foreach (var r in data) Row(r);
    }
}
