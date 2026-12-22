using Regard.Core.Export;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>export xlsx</c>: the filtered, sorted contact list as Excel file.</summary>
internal static class ExportCommands
{
    private static readonly Dictionary<string, ExportColumn> Columns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["company"] = ExportColumn.Company, ["name"] = ExportColumn.Name, ["zip"] = ExportColumn.Zip, ["city"] = ExportColumn.City,
        ["status"] = ExportColumn.Status, ["phone"] = ExportColumn.Phone, ["email"] = ExportColumn.Email, ["email"] = ExportColumn.Email,
        ["lastreached"] = ExportColumn.LastReached,
        ["phonelabel"] = ExportColumn.PhoneLabel, ["emaillabel"] = ExportColumn.EmailLabel, ["email-label"] = ExportColumn.EmailLabel,
    };

    public static IEnumerable<CliCommand> All()
    {
        yield return new(["export", "xlsx"], "Save the contact list (filtered and sorted like contact list) as an Excel file",
            "export xlsx --out <file.xlsx> [--columns company,name,zip,city,status,phone,phonelabel,email,emaillabel,lastreached] [filters as for contact list]",
            XlsxAsync, ["out", "columns", .. QueryOptions.Options], [.. QueryOptions.Flags],
            Examples: ["export xlsx --out C:\\Temp\\customers.xlsx --status CUS --where \"zip^=777\" --columns company,name,city,phone"]);
    }

    private static async Task<int> XlsxAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var path = Path.GetFullPath(ctx.Require("out"));
        var columns = new List<ExportColumn>();
        foreach (var name in ctx.OptCsv("columns"))
        {
            if (!CliAliases.TryGet(Columns, "Cli.Aliases.Columns", name, out var col))
                throw new UsageException(Loc.Format("Cli.Export.UnknownColumn", name, "company, name, zip, city, status, phone, phonelabel, email, emaillabel, lastreached"));
            if (!columns.Contains(col)) columns.Add(col);
        }
        if (columns.Count == 0) columns.AddRange(Enum.GetValues<ExportColumn>());

        var query = await QueryOptions.BuildAsync(ctx);
        if (File.Exists(path) && !await ctx.ConfirmAsync(Loc.Format("Cli.Backup.TheFileExistsAndWill", path)))
            return ctx.Emit(new { path, rows = 0, exported = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
        var count = await ctx.Svc.Export.ExportAsync(query, columns, path);
        return ctx.Emit(new { path, rows = count, columns = columns.Select(c => c.ToString()) },
            () => ctx.Line(Loc.Format("Cli.Export.ContactsExportedTo", count, path, string.Join(", ", columns.Select(ExcelExporter.Header)))));
    }
}
