using System.IO.Compression;
using Microsoft.Data.Sqlite;

namespace Regard.Core.Tests;

/// <summary>A temp parent folder; the data folders under test live inside it so that staging and pre-restore siblings are found and cleaned up.</summary>
public sealed class TempFolder : IDisposable
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // these tests check the German texts

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "regard-w3-" + Guid.NewGuid().ToString("N"));

    public TempFolder() => Directory.CreateDirectory(Root);

    public string Sub(string name) => Path.Combine(Root, name);

    public string[] Siblings(string pattern) =>
        Directory.GetDirectories(Root, pattern).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray()!;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public class BackupRestoreTests
{
    private static async Task<(RegardDatabase Db, ContactService Contacts, long ContactId)> NewDataAsync(string dir, string lastName)
    {
        var db = RegardDatabase.Open(dir);
        var contacts = new ContactService(db);
        var id = await contacts.CreateAsync(new Contact { LastName = lastName });
        return (db, contacts, id);
    }

    private static async Task<string> MakeBackupAsync(string dataDir, string zip)
    {
        await new BackupService(RegardDatabase.Open(dataDir)).CreateAsync(zip);
        return zip;
    }

    /// <summary>A zip with regard.db written by <paramref name="prepare"/> from a fresh database.</summary>
    private static string MakeZipWithDatabase(TempFolder t, string name, Action<SqliteConnection> prepare)
    {
        var dir = t.Sub("zipsrc-" + name);
        RegardDatabase.Open(dir);
        var db = Path.Combine(dir, "regard.db");
        using (var conn = new SqliteConnection($"Data Source={db};Pooling=False"))
        {
            conn.Open();
            prepare(conn);
        }
        SqliteConnection.ClearAllPools();
        var zip = t.Sub(name + ".zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            z.CreateEntryFromFile(db, "regard.db");
        return zip;
    }

    private static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static async Task AssertCurrentDataIntactAsync(TempFolder t, string dataDir, long contactId, string lastName)
    {
        var contact = await new ContactService(RegardDatabase.Open(dataDir)).GetAsync(contactId);
        Assert.Equal(lastName, contact!.LastName);
        Assert.Empty(t.Siblings("data.restore-*"));      // no staging folder left behind
        Assert.Empty(t.Siblings("data.pre-restore-*"));  // nothing was moved aside
    }

    [Fact]
    public async Task Restore_of_a_corrupt_zip_leaves_current_data_untouched()
    {
        using var t = new TempFolder();
        var data = t.Sub("data");
        var (_, _, id) = await NewDataAsync(data, "Current");
        var bad = t.Sub("bad.zip");
        File.WriteAllText(bad, "this is not a zip file");

        await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.RestoreAsync(bad, data, overwrite: true));
        await AssertCurrentDataIntactAsync(t, data, id, "Current");
    }

    [Fact]
    public async Task Restore_of_a_zip_without_database_leaves_current_data_untouched()
    {
        using var t = new TempFolder();
        var data = t.Sub("data");
        var (_, _, id) = await NewDataAsync(data, "Current");
        var zip = t.Sub("nodb.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) z.CreateEntry("attachments/a.txt");

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.RestoreAsync(zip, data, overwrite: true));
        Assert.Contains("regard.db", ex.Message);
        await AssertCurrentDataIntactAsync(t, data, id, "Current");
    }

    [Fact]
    public async Task Restore_of_a_zip_with_a_damaged_database_is_refused_and_data_stays()
    {
        using var t = new TempFolder();
        var data = t.Sub("data");
        var (_, _, id) = await NewDataAsync(data, "Current");
        var zip = t.Sub("garbage.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var w = new StreamWriter(z.CreateEntry("regard.db").Open()))
            w.Write(new string('x', 5000));

        await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.RestoreAsync(zip, data, overwrite: true));
        await AssertCurrentDataIntactAsync(t, data, id, "Current");
    }

    [Fact]
    public async Task Restore_of_an_empty_database_file_is_refused()
    {
        using var t = new TempFolder();
        var data = t.Sub("data");
        var (_, _, id) = await NewDataAsync(data, "Current");
        var zip = t.Sub("empty.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) z.CreateEntry("regard.db");

        await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.RestoreAsync(zip, data, overwrite: true));
        await AssertCurrentDataIntactAsync(t, data, id, "Current");
    }

    [Fact]
    public async Task Restore_of_a_backup_with_a_newer_schema_is_refused()
    {
        using var t = new TempFolder();
        var data = t.Sub("data");
        var (_, _, id) = await NewDataAsync(data, "Current");
        var zip = MakeZipWithDatabase(t, "newer", c => Exec(c, $"PRAGMA user_version = {RegardDatabase.CurrentSchemaVersion + 1}"));

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.RestoreAsync(zip, data, overwrite: true));
        Assert.Contains("neueren", ex.Message);
        await AssertCurrentDataIntactAsync(t, data, id, "Current");
    }

    [Fact]
    public async Task Restore_of_a_backup_with_an_older_schema_is_accepted_and_migrated_on_open()
    {
        using var t = new TempFolder();
        var data = t.Sub("data");
        await NewDataAsync(data, "Current");
        var zip = MakeZipWithDatabase(t, "older", c =>
        {
            Exec(c, "INSERT INTO contact(kind,last_name,created_at,updated_at) VALUES('person','Older','2026-01-01T00:00:00+01:00','2026-01-01T00:00:00+01:00')");
            Exec(c, "DROP TABLE meta; PRAGMA user_version = 1");
        });

        await BackupService.RestoreAsync(zip, data, overwrite: true);
        var db = RegardDatabase.Open(data); // runs migration 2 again
        var rows = await new ContactSearch(db).SearchAsync(new ContactQuery());
        Assert.Equal("Older", Assert.Single(rows).DisplayName);
    }

    [Fact]
    public async Task Restore_swaps_by_rename_and_keeps_the_previous_data_as_pre_restore_folder()
    {
        using var t = new TempFolder();
        var src = t.Sub("src");
        await NewDataAsync(src, "FromBackup");
        var zip = await MakeBackupAsync(src, t.Sub("b.zip"));

        var data = t.Sub("data");
        var (_, _, oldId) = await NewDataAsync(data, "Previous");
        Directory.CreateDirectory(Path.Combine(data, "logs"));
        File.WriteAllText(Path.Combine(data, "logs", "crash.log"), "log");

        var clock = new TestTime(new DateTimeOffset(2026, 7, 1, 9, 30, 15, TimeSpan.FromHours(2)));
        await BackupService.RestoreAsync(zip, data, overwrite: true, time: clock);

        var search = new ContactSearch(RegardDatabase.Open(data));
        Assert.Equal("FromBackup", Assert.Single(await search.SearchAsync(new ContactQuery())).DisplayName);
        Assert.Empty(t.Siblings("data.restore-*"));

        var pre = Assert.Single(t.Siblings("data.pre-restore-*"));
        Assert.Equal("data.pre-restore-20260701-093015", pre);
        var old = await new ContactService(RegardDatabase.Open(t.Sub(pre))).GetAsync(oldId);
        Assert.Equal("Previous", old!.LastName);
        Assert.True(File.Exists(Path.Combine(data, "logs", "crash.log")), "logs are carried over to the restored folder");
    }

    [Fact]
    public async Task Only_the_newest_pre_restore_folder_is_kept()
    {
        using var t = new TempFolder();
        var src = t.Sub("src");
        await NewDataAsync(src, "FromBackup");
        var zip = await MakeBackupAsync(src, t.Sub("b.zip"));
        var data = t.Sub("data");
        await NewDataAsync(data, "One");

        await BackupService.RestoreAsync(zip, data, overwrite: true, time: new TestTime(new DateTimeOffset(2026, 7, 1, 9, 0, 0, TimeSpan.FromHours(2))));
        // make the data different again, then restore a second time
        await new ContactService(RegardDatabase.Open(data)).CreateAsync(new Contact { LastName = "Two" });
        await BackupService.RestoreAsync(zip, data, overwrite: true, time: new TestTime(new DateTimeOffset(2026, 7, 2, 9, 0, 0, TimeSpan.FromHours(2))));

        var pre = Assert.Single(t.Siblings("data.pre-restore-*"));
        Assert.Equal("data.pre-restore-20260702-090000", pre);
        var rows = await new ContactSearch(RegardDatabase.Open(t.Sub(pre))).SearchAsync(new ContactQuery());
        Assert.Contains(rows, r => r.DisplayName == "Two");
    }

    [Fact]
    public async Task Restore_into_a_new_folder_works_and_leaves_no_staging_folder()
    {
        using var t = new TempFolder();
        var src = t.Sub("src");
        await NewDataAsync(src, "FromBackup");
        var zip = await MakeBackupAsync(src, t.Sub("b.zip"));

        var data = t.Sub("brand-new");
        await BackupService.RestoreAsync(zip, data);
        Assert.Single(await new ContactSearch(RegardDatabase.Open(data)).SearchAsync(new ContactQuery()));
        Assert.Empty(t.Siblings("brand-new.restore-*"));
    }

    [Fact]
    public async Task A_failed_swap_leaves_the_current_data_untouched()
    {
        using var t = new TempFolder();
        var src = t.Sub("src");
        await NewDataAsync(src, "FromBackup");
        var zip = await MakeBackupAsync(src, t.Sub("b.zip"));
        var data = t.Sub("data");
        var (_, _, id) = await NewDataAsync(data, "Current");

        // A file in use inside the data folder makes the folder rename fail.
        using (new FileStream(Path.Combine(data, "attachments", "locked.bin"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => BackupService.RestoreAsync(zip, data, overwrite: true));
        }
        await AssertCurrentDataIntactAsync(t, data, id, "Current");
    }

    [Fact]
    public async Task Restore_still_refuses_data_without_overwrite_and_changes_nothing()
    {
        using var t = new TempFolder();
        var src = t.Sub("src");
        await NewDataAsync(src, "FromBackup");
        var zip = await MakeBackupAsync(src, t.Sub("b.zip"));
        var data = t.Sub("data");
        var (_, _, id) = await NewDataAsync(data, "Current");

        await Assert.ThrowsAsync<RestoreRefusedException>(() => BackupService.RestoreAsync(zip, data));
        await AssertCurrentDataIntactAsync(t, data, id, "Current");
    }

    [Fact]
    public async Task Create_writes_through_a_tmp_file_and_replaces_an_existing_backup_only_when_complete()
    {
        using var env = new TestEnv();
        await env.Contacts.CreateAsync(new Contact { LastName = "Backup" });
        using var t = new TempFolder();
        var zip = t.Sub("out.zip");
        File.WriteAllText(zip, "old backup content");
        File.WriteAllText(zip + ".tmp", "stale temp from an earlier crash");

        await new BackupService(env.Db).CreateAsync(zip);

        Assert.False(File.Exists(zip + ".tmp"));
        using var z = ZipFile.OpenRead(zip);
        Assert.NotNull(z.GetEntry("regard.db"));
    }

    [Fact]
    public async Task Create_failure_keeps_the_old_backup_and_leaves_no_tmp_file()
    {
        using var env = new TestEnv();
        using var t = new TempFolder();
        var zip = t.Sub("out.zip");
        File.WriteAllText(zip, "old backup content");
        // A directory called "<out>.tmp" makes writing the temp file impossible, like a full disk would.
        Directory.CreateDirectory(zip + ".tmp");

        await Assert.ThrowsAnyAsync<Exception>(() => new BackupService(env.Db).CreateAsync(zip));
        Assert.Equal("old backup content", File.ReadAllText(zip));
    }

    [Fact]
    public async Task Create_refuses_a_target_inside_the_data_folder()
    {
        using var env = new TestEnv();
        var service = new BackupService(env.Db);

        var ex1 = await Assert.ThrowsAsync<RegardValidationException>(() => service.CreateAsync(Path.Combine(env.Dir, "backup.zip")));
        Assert.Equal("Backup.Error.InsideDataFolder", ex1.Key);
        await Assert.ThrowsAsync<RegardValidationException>(() => service.CreateAsync(Path.Combine(env.Dir, "attachments", "x.zip")));
        await Assert.ThrowsAsync<RegardValidationException>(() => service.CreateAsync(Path.Combine(env.Dir, "sub", "..", "y.zip")));
        Assert.False(File.Exists(Path.Combine(env.Dir, "backup.zip")));

        // a sibling folder with the same name prefix is outside the data folder
        using var t = new TempFolder();
        await service.CreateAsync(t.Sub("ok.zip"));
        Assert.True(File.Exists(t.Sub("ok.zip")));
    }

    [Fact]
    public async Task Create_removes_orphan_attachment_files_first()
    {
        using var env = new TestEnv();
        var orphan = Path.Combine(env.Db.AttachmentsDir, "aaaaaaaa00000001.bin");
        File.WriteAllText(orphan, "dead weight");
        File.SetLastWriteTimeUtc(orphan, DateTime.UtcNow.AddDays(-2));
        using var t = new TempFolder();
        var zip = t.Sub("o.zip");

        await new BackupService(env.Db).CreateAsync(zip);

        using var z = ZipFile.OpenRead(zip);
        Assert.DoesNotContain(z.Entries, e => e.FullName.Contains("aaaaaaaa00000001.bin"));
        Assert.False(File.Exists(orphan));
    }
}
