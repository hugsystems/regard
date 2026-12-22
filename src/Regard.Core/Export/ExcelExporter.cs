using ClosedXML.Excel;
using Regard.Core.Models;
using Regard.Localization;

namespace Regard.Core.Export;

public enum ExportColumn { Company, Name, Zip, City, Status, Phone, PhoneLabel, Email, EmailLabel, LastReached }

/// <summary>Writes contact list rows to .xlsx.</summary>
public static class ExcelExporter
{
    /// <summary>The column title in the current language (<c>Export.Column.*</c>).</summary>
    public static string Header(ExportColumn column) => Loc.Get("Export.Column." + column);

    public static void Export(string path, IEnumerable<ContactListRow> rows, IReadOnlyList<ExportColumn> columns)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (columns == null || columns.Count == 0) throw new ArgumentException("Select at least one column.", nameof(columns));
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(Loc.Get("Export.Sheet"));

        for (var c = 0; c < columns.Count; c++)
        {
            var cell = ws.Cell(1, c + 1);
            cell.Value = Header(columns[c]);
            cell.Style.Font.Bold = true;
        }

        var r = 2;
        foreach (var row in rows)
        {
            for (var c = 0; c < columns.Count; c++)
            {
                var cell = ws.Cell(r, c + 1);
                switch (columns[c])
                {
                    case ExportColumn.LastReached:
                        if (row.LastReached is { } when)
                        {
                            cell.Value = when.DateTime; // local wall-clock time as stored
                            cell.Style.DateFormat.Format = Loc.Get("Format.DateTime");
                        }
                        break;
                    default:
                        SetText(cell, Text(row, columns[c]));
                        break;
                }
            }
            r++;
        }

        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, Math.Max(1, r - 1), columns.Count).SetAutoFilter();
        ws.Columns().AdjustToContents(1, Math.Min(r, 500), 8, 60);
        wb.SaveAs(path);
    }

    private static void SetText(IXLCell cell, string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        cell.Value = text; // a string stays text: ZIPs with leading zeros stay intact
    }

    private static string? Text(ContactListRow row, ExportColumn column) => column switch
    {
        ExportColumn.Company => row.Company,
        ExportColumn.Name => row.DisplayName,
        ExportColumn.Zip => row.Zip,
        ExportColumn.City => row.City,
        ExportColumn.Status => row.StatusLabel,
        ExportColumn.Phone => row.MainPhone,
        ExportColumn.PhoneLabel => row.MainPhoneLabel,
        ExportColumn.Email => row.MainEmail,
        ExportColumn.EmailLabel => row.MainEmailLabel,
        _ => null,
    };
}
