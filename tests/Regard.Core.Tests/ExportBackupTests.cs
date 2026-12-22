using ClosedXML.Excel;

namespace Regard.Core.Tests;

public class ExcelExporterTests
{
    [Fact]
    public void The_titles_and_the_sheet_name_follow_the_language()
    {
        using var env = new TestEnv();
        var path = Path.Combine(env.Dir, "out", "de.xlsx");
        using (Regard.Localization.Loc.Scope("de"))
            ExcelExporter.Export(path, [new ContactListRow { Id = 1, DisplayName = "A" }], new[] { ExportColumn.Company, ExportColumn.Zip, ExportColumn.City, ExportColumn.LastReached });
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet(1);
        Assert.Equal("Kontakte", ws.Name);
        Assert.Equal(new[] { "Firma", "PLZ", "Ort", "Zuletzt erreicht" }, new[] { 1, 2, 3, 4 }.Select(c => ws.Cell(1, c).GetString()).ToArray());
    }

    [Fact]
    public void Writes_selected_columns_with_header_autofilter_and_real_dates()
    {
        using var env = new TestEnv();
        var reached = new DateTimeOffset(2026, 3, 2, 14, 30, 0, TimeSpan.FromHours(1));
        var rows = new[]
        {
            new ContactListRow { Id = 1, Company = "Kessler Logistics GmbH", DisplayName = "Müller, Jörg", Zip = "07713", City = "Köln", StatusCode = "CUS", StatusLabel = "Customer", MainPhone = "07832 555-120", MainEmail = "a@example.com", LastReached = reached },
            new ContactListRow { Id = 2, Company = null, DisplayName = "Nur Name", LastReached = null },
        };
        var path = Path.Combine(env.Dir, "out", "export.xlsx");
        ExcelExporter.Export(path, rows, new[] { ExportColumn.Company, ExportColumn.Name, ExportColumn.Zip, ExportColumn.City, ExportColumn.Status, ExportColumn.LastReached });

        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet(1);
        Assert.Equal("Company", ws.Cell(1, 1).GetString());
        Assert.Equal("Last contact", ws.Cell(1, 6).GetString());
        Assert.True(ws.Cell(1, 1).Style.Font.Bold);
        Assert.True(ws.AutoFilter.IsEnabled);
        Assert.Equal("Müller, Jörg", ws.Cell(2, 2).GetString());
        Assert.Equal("07713", ws.Cell(2, 3).GetString()); // leading zero kept (text)
        Assert.Equal("Köln", ws.Cell(2, 4).GetString());
        Assert.Equal("Customer", ws.Cell(2, 5).GetString());
        Assert.Equal(XLDataType.DateTime, ws.Cell(2, 6).DataType);
        Assert.Equal(reached.DateTime, ws.Cell(2, 6).GetDateTime());
        Assert.True(ws.Cell(3, 6).IsEmpty());
        Assert.True(ws.Column(1).Width > 10);
        Assert.Equal(3, ws.LastRowUsed()!.RowNumber());
        Assert.Equal(6, ws.LastColumnUsed()!.ColumnNumber());
    }

    [Fact]
    public void Requires_at_least_one_column()
    {
        using var env = new TestEnv();
        Assert.Throws<ArgumentException>(() => ExcelExporter.Export(Path.Combine(env.Dir, "x.xlsx"), Array.Empty<ContactListRow>(), Array.Empty<ExportColumn>()));
    }
}

public class BackupServiceTests
{
    [Fact]
    public async Task Create_and_restore_roundtrip_including_attachments()
    {
        using var src = new TestEnv();
        var id = await src.Contacts.CreateAsync(new Contact { LastName = "Müller", Company = "Roundtrip GmbH" });
        var hist = await src.History.AddAsync(new HistoryEntry { ContactId = id, Type = HistoryTypes.Note, OccurredAt = src.Time.GetLocalNow(), Subject = "s" });
        var att = await src.Attachments.AddAsync(OwnerTypes.History, hist, src.WriteFile("doc.txt", "attachment-content"));
        var zip = src.Dir + ".zip"; // outside the data folder (a backup inside it is refused)

        await new BackupService(src.Db).CreateAsync(zip);
        Assert.True(File.Exists(zip));
        using (var z = System.IO.Compression.ZipFile.OpenRead(zip))
        {
            var names = z.Entries.Select(e => e.FullName).ToArray();
            Assert.Contains("regard.db", names);
            Assert.Contains("attachments/" + att.StoredName, names);
            Assert.DoesNotContain(names, n => n.EndsWith("-wal") || n.EndsWith("-shm"));
        }

        using var dst = new TestEnv();
        var target = Path.Combine(dst.Dir, "restored");
        await BackupService.RestoreAsync(zip, target);

        var db = RegardDatabase.Open(target);
        var contacts = new ContactService(db);
        var c = (await contacts.GetAsync(id))!;
        Assert.Equal("Roundtrip GmbH", c.Company);
        var found = await new ContactSearch(db).SearchAsync(new ContactQuery { QuickText = "mueller" });
        Assert.Single(found);
        var attachments = new AttachmentService(db);
        var restored = Assert.Single(await attachments.ListAsync(OwnerTypes.History, hist));
        Assert.Equal("attachment-content", File.ReadAllText(attachments.GetFullPath(restored)));
    }

    [Fact]
    public async Task Backup_works_while_db_is_in_use_with_open_wal()
    {
        using var env = new TestEnv();
        await using var keepOpen = await env.Db.OpenConnectionAsync();
        await env.Contacts.CreateAsync(new Contact { LastName = "WalData" });
        var zip = env.Dir + ".zip";
        await new BackupService(env.Db).CreateAsync(zip);
        using var dst = new TestEnv();
        var target = Path.Combine(dst.Dir, "r");
        await BackupService.RestoreAsync(zip, target);
        Assert.Single(await new ContactSearch(RegardDatabase.Open(target)).SearchAsync(new ContactQuery { QuickText = "waldata" }));
    }

    [Fact]
    public async Task Restore_refuses_target_with_data_unless_overwrite()
    {
        using var src = new TestEnv();
        await src.Contacts.CreateAsync(new Contact { LastName = "FromBackup" });
        var zip = src.Dir + ".zip";
        await new BackupService(src.Db).CreateAsync(zip);

        using var dst = new TestEnv();
        await dst.Contacts.CreateAsync(new Contact { LastName = "Existing" });
        await Assert.ThrowsAsync<RestoreRefusedException>(() => BackupService.RestoreAsync(zip, dst.Dir));
        Assert.Single(await dst.Search.SearchAsync(new ContactQuery { QuickText = "existing" }));

        await BackupService.RestoreAsync(zip, dst.Dir, overwrite: true);
        var db = RegardDatabase.Open(dst.Dir);
        var search = new ContactSearch(db);
        Assert.Empty(await search.SearchAsync(new ContactQuery { QuickText = "existing" }));
        Assert.Single(await search.SearchAsync(new ContactQuery { QuickText = "frombackup" }));
    }

    [Fact]
    public async Task Restore_into_empty_fresh_database_folder_is_allowed()
    {
        using var src = new TestEnv();
        await src.Contacts.CreateAsync(new Contact { LastName = "X" });
        var zip = src.Dir + ".zip";
        await new BackupService(src.Db).CreateAsync(zip);
        using var dst = new TestEnv(); // freshly created, only seeded statuses
        await BackupService.RestoreAsync(zip, dst.Dir);
        Assert.Single(await new ContactSearch(RegardDatabase.Open(dst.Dir)).SearchAsync(new ContactQuery()));
    }

    [Fact]
    public async Task Restore_rejects_zip_without_database_and_zip_slip()
    {
        using var env = new TestEnv();
        var bad = env.Dir + "-bad.zip";
        using (var z = System.IO.Compression.ZipFile.Open(bad, System.IO.Compression.ZipArchiveMode.Create))
            z.CreateEntry("readme.txt");
        await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.RestoreAsync(bad, Path.Combine(env.Dir, "t1")));

        var slip = env.Dir + "-slip.zip";
        using (var z = System.IO.Compression.ZipFile.Open(slip, System.IO.Compression.ZipArchiveMode.Create))
        {
            z.CreateEntry("regard.db");
            z.CreateEntry("attachments/../../evil.txt");
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.RestoreAsync(slip, Path.Combine(env.Dir, "t2")));
        Assert.False(File.Exists(Path.Combine(env.Dir, "evil.txt")));
    }
}
