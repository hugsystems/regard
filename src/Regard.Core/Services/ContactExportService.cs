using Regard.Core.Data;
using Regard.Core.Export;
using Regard.Core.Search;

namespace Regard.Core.Services;

/// <summary>Runs a contact query and writes the result (filtered and sorted exactly like the list) to .xlsx.</summary>
public sealed class ContactExportService
{
    private readonly ContactSearch _search;

    public ContactExportService(RegardDatabase db) => _search = new ContactSearch(db);

    /// <summary>Returns the number of exported rows.</summary>
    public async Task<int> ExportAsync(ContactQuery query, IReadOnlyList<ExportColumn> columns, string path, CancellationToken ct = default)
    {
        var rows = await _search.SearchAsync(query, ct);
        ExcelExporter.Export(path, rows, columns);
        return rows.Count;
    }
}
