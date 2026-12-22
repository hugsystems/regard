using System.Text.RegularExpressions;
using Regard.Core.Search;
using Regard.Localization;

namespace Regard.Cli;

/// <summary>
/// Query options shared by <c>contact list/search</c>, <c>export xlsx</c> and <c>search saved save</c>:
/// <c>--text</c>, <c>--status A,B</c>, <c>--where "zip^=777"</c> (repeatable), <c>--sort col</c>, <c>--desc</c>.
/// Operators: <c>^=</c> begins with, <c>~=</c> contains, <c>==</c> is, <c>?</c> is empty.
/// </summary>
public static partial class QueryOptions
{
    public static readonly string[] Options = ["text", "status", "where", "sort"];
    public static readonly string[] Flags = ["desc"];

    [GeneratedRegex(@"^\s*([\p{L}_-]+)\s*(\^=|~=|==|\?)\s*(.*)$")]
    private static partial Regex WherePattern();

    // Canonical (English) names; the words of the other language are aliases from the string tables (Cli.Aliases.*).
    private static readonly Dictionary<string, ContactField> Fields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["zip"] = ContactField.Plz, ["name"] = ContactField.Name, ["company"] = ContactField.Firma, ["city"] = ContactField.Ort,
        ["status"] = ContactField.Status, ["phone"] = ContactField.Telefon, ["email"] = ContactField.Email, ["email"] = ContactField.Email,
        ["tag"] = ContactField.Schlagwort,
    };

    private static readonly Dictionary<string, ContactSortColumn> Sorts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["company"] = ContactSortColumn.Company, ["name"] = ContactSortColumn.Name, ["zip"] = ContactSortColumn.Zip, ["city"] = ContactSortColumn.City,
        ["status"] = ContactSortColumn.Status, ["phone"] = ContactSortColumn.Phone, ["lastreached"] = ContactSortColumn.LastReached,
    };

    public static string FieldNames => "zip, name, company, city, status, phone, email, tag";
    public static string SortNames => "company, name, zip, city, status, phone, lastreached";

    public static ContactCondition ParseCondition(string text)
    {
        var m = WherePattern().Match(text);
        if (!m.Success)
            throw new UsageException(Loc.Format("Cli.QueryOptions.WhereIsNotValidForm", text));
        if (!CliAliases.TryGet(Fields, "Cli.Aliases.Fields", m.Groups[1].Value, out var field))
            throw new UsageException(Loc.Format("Cli.QueryOptions.WhereFieldIsUnknownAllowed", m.Groups[1].Value, FieldNames));
        var op = m.Groups[2].Value switch
        {
            "^=" => ConditionOperator.BeginsWith,
            "~=" => ConditionOperator.Contains,
            "==" => ConditionOperator.Equals,
            _ => ConditionOperator.IsEmpty,
        };
        var value = m.Groups[3].Value.Trim();
        if (op != ConditionOperator.IsEmpty && value.Length == 0)
            throw new UsageException(Loc.Format("Cli.QueryOptions.WhereValueMissing", text));
        return new ContactCondition(field, op, op == ConditionOperator.IsEmpty ? "" : value);
    }

    /// <summary>Builds the query. <paramref name="positionalText"/> (for <c>contact search kessler</c>) is used when --text is absent.</summary>
    public static async Task<ContactQuery> BuildAsync(CliContext ctx, string? positionalText = null)
    {
        var q = new ContactQuery { QuickText = ctx.Opt("text") ?? positionalText, Descending = ctx.Flag("desc") };

        var requested = ctx.OptCsv("status");
        if (requested.Count > 0)
        {
            var known = await ctx.Svc.Statuses.ListAsync();
            foreach (var r in requested)
            {
                var hit = known.FirstOrDefault(s => string.Equals(s.Code, r, StringComparison.OrdinalIgnoreCase)
                                                    || string.Equals(s.Label, r, StringComparison.OrdinalIgnoreCase))
                          ?? throw new UsageException(Loc.Format("Cli.QueryOptions.StatusIsNotAStatus", r, string.Join(", ", known.Select(s => s.Code))));
                if (!q.StatusCodes.Contains(hit.Code)) q.StatusCodes.Add(hit.Code);
            }
        }

        foreach (var w in ctx.OptAll("where")) q.Conditions.Add(ParseCondition(w));

        if (ctx.Opt("sort") is { } sort)
            q.SortBy = CliAliases.TryGet(Sorts, "Cli.Aliases.Sorts", sort, out var col)
                ? col : throw new UsageException(Loc.Format("Cli.QueryOptions.SortIsUnknownAllowed", sort, SortNames));
        return q;
    }

    /// <summary>One-line description for human output, e.g. <c>Text "kessler", Status CUS, zip^=777</c>.</summary>
    public static string Describe(ContactQuery q)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(q.QuickText)) parts.Add(Loc.Format("Cli.Describe.Text", q.QuickText));
        if (q.StatusCodes.Count > 0) parts.Add(Loc.Format("Cli.Describe.Status", string.Join("/", q.StatusCodes)));
        foreach (var c in q.Conditions)
            parts.Add(c.Operator switch
            {
                ConditionOperator.BeginsWith => $"{c.Field}^={c.Value}",
                ConditionOperator.Contains => $"{c.Field}~={c.Value}",
                ConditionOperator.Equals => $"{c.Field}=={c.Value}",
                _ => $"{c.Field}?",
            });
        return parts.Count == 0 ? Loc.Get("Cli.QueryOptions.AllContacts") : string.Join(", ", parts);
    }
}
