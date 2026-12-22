using System.Text;

namespace Regard.Core.Data;

/// <summary>
/// The German words that earlier versions stored for types, priorities and kinds, and the stable keys that replace them (migration 7).
/// This is the only place of the code base where those words appear besides the German string table; the "no German literal" test
/// allows exactly this file for that reason. Free text that users typed is never touched.
/// </summary>
internal static class LegacyValues
{
    private static readonly (string Table, string Column, (string Old, string New)[] Map)[] Columns =
    {
        ("activity", "type", new[] { ("Besprechung", "meeting"), ("Anruf", "call"), ("Aufgabe", "task") }),
        ("activity", "priority", new[] { ("Niedrig", "low"), ("Normal", "normal"), ("Hoch", "high") }),
        ("history", "type", new[]
        {
            ("Anruf", "call"), ("Besprechung", "meeting"), ("Brief", "letter"), ("E-Mail", "email"), ("Notiz", "note"),
            ("Aufgabe", "task"), ("Sonstiges", "other"),
        }),
        ("phone", "kind", new[] { ("Geschäft", "business"), ("Mobil", "mobile"), ("Fax", "fax"), ("Privat", "private"), ("Zentrale", "central") }),
        ("email", "kind", new[] { ("Geschäft", "business"), ("Privat", "private") }),
        ("address", "kind", new[] { ("Geschäft", "business"), ("Privat", "private"), ("Rechnung", "invoice"), ("Lieferung", "delivery") }),
    };

    /// <summary>One UPDATE per column that maps every known old word to its key (a value that is no old word stays as it is).</summary>
    public static string MigrationSql { get; } = Build();

    private static string Build()
    {
        var sb = new StringBuilder();
        foreach (var (table, column, map) in Columns)
        {
            sb.Append($"UPDATE {table} SET {column} = CASE {column}");
            foreach (var (old, key) in map) sb.Append($" WHEN '{old}' THEN '{key}'");
            sb.Append($" ELSE {column} END;\n");
        }
        return sb.ToString();
    }
}
