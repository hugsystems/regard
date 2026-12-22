using System.IO.Compression;

namespace Regard.Core.Tests;

/// <summary>A restore may only go into an empty/new folder or a Regard data folder, accepts only what Regard writes and has limits.</summary>
public class RestoreSafetyTests : IDisposable
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // these tests check the German texts

    private readonly string _root = Path.Combine(Path.GetTempPath(), "regard-restore-safety-" + Guid.NewGuid().ToString("N"));

    public RestoreSafetyTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string Sub(string name) => Path.Combine(_root, name);

    /// <summary>A real backup zip of a database with one contact.</summary>
    private async Task<string> GoodZipAsync(string name = "good.zip")
    {
        var src = Sub("src-" + Guid.NewGuid().ToString("N")[..6]);
        var db = RegardDatabase.Open(src);
        await new ContactService(db).CreateAsync(new Contact { LastName = "AusDerSicherung" });
        var zip = Sub(name);
        await new BackupService(db).CreateAsync(zip);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return zip;
    }

    private static void AddEntry(string zipPath, string name, byte[]? data = null)
    {
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Update);
        using var s = zip.CreateEntry(name).Open();
        s.Write(data ?? "x"u8.ToArray());
    }

    private static string[] Snapshot(string dir) =>
        Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dir, f)).OrderBy(x => x).ToArray();

    // ---- N1: never touch foreign data ----

    [Fact]
    public async Task Restore_into_a_folder_with_foreign_files_is_refused_and_nothing_is_touched()
    {
        var zip = await GoodZipAsync();
        var victim = Sub("victim");
        Directory.CreateDirectory(Path.Combine(victim, "sub"));
        File.WriteAllText(Path.Combine(victim, "important.txt"), "wichtig");
        File.WriteAllText(Path.Combine(victim, "sub", "b.txt"), "auch wichtig");
        var before = Snapshot(victim);
        var siblings = Snapshot(_root);

        var ex = await Assert.ThrowsAsync<RestoreRefusedException>(() => BackupService.RestoreAsync(zip, victim));
        Assert.False(ex.CanOverwrite);
        Assert.Contains("nicht zu Regard", ex.Message);
        Assert.Equal("wichtig", File.ReadAllText(Path.Combine(victim, "important.txt")));
        Assert.Equal(before, Snapshot(victim));
        Assert.Equal(siblings, Snapshot(_root));   // no staging folder, no ".pre-restore" left behind

        // also with overwrite
        await Assert.ThrowsAsync<RestoreRefusedException>(() => BackupService.RestoreAsync(zip, victim, overwrite: true));
        Assert.Equal(before, Snapshot(victim));
    }

    [Fact]
    public async Task Restore_into_a_folder_with_a_foreign_database_file_is_refused()
    {
        var zip = await GoodZipAsync();
        var victim = Sub("fremd-db");
        Directory.CreateDirectory(victim);
        File.WriteAllText(Path.Combine(victim, "regard.db"), "das ist keine Datenbank");
        await Assert.ThrowsAsync<RestoreRefusedException>(() => BackupService.RestoreAsync(zip, victim, overwrite: true));
        Assert.Equal("das ist keine Datenbank", File.ReadAllText(Path.Combine(victim, "regard.db")));
    }

    [Fact]
    public async Task Restore_into_a_new_an_empty_or_only_logs_folder_works()
    {
        var zip = await GoodZipAsync();

        var fresh = Sub("neu");
        await BackupService.RestoreAsync(zip, fresh);
        Assert.True(DataFolderGuard.IsRegardData(fresh));

        var empty = Sub("leer");
        Directory.CreateDirectory(empty);
        await BackupService.RestoreAsync(zip, empty);
        Assert.True(DataFolderGuard.IsRegardData(empty));

        var logsOnly = Sub("nur-logs");
        Directory.CreateDirectory(Path.Combine(logsOnly, "logs"));
        File.WriteAllText(Path.Combine(logsOnly, "logs", "crash.log"), "alt");
        await BackupService.RestoreAsync(zip, logsOnly);
        Assert.True(DataFolderGuard.IsRegardData(logsOnly));
        Assert.True(File.Exists(Path.Combine(logsOnly, "logs", "crash.log")));   // logs belong to the folder
        Assert.DoesNotContain(Directory.EnumerateDirectories(_root), d => Path.GetFileName(d).StartsWith("nur-logs.pre-restore-"));   // nothing worth keeping
    }

    [Fact]
    public async Task Restore_into_a_regard_data_folder_still_needs_overwrite()
    {
        var zip = await GoodZipAsync();
        var data = Sub("daten");
        var db = RegardDatabase.Open(data);
        await new ContactService(db).CreateAsync(new Contact { LastName = "Vorhanden" });
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var ex = await Assert.ThrowsAsync<RestoreRefusedException>(() => BackupService.RestoreAsync(zip, data));
        Assert.True(ex.CanOverwrite);
        await BackupService.RestoreAsync(zip, data, overwrite: true);
        Assert.Single(Directory.EnumerateDirectories(_root), d => Path.GetFileName(d).StartsWith("daten.pre-restore-"));   // the previous state is kept
    }

    // ---- R2-10, N4: only what Regard writes ----

    [Theory]
    [InlineData("attachments/aaaaaaaa00000001.txt:ads")]    // alternate data stream
    [InlineData("attachments/sub/aaaaaaaa00000001.exe")]    // sub folder
    [InlineData("attachments/CON")]                           // reserved device name
    [InlineData("attachments/NUL.txt")]
    [InlineData("attachments/../evil.txt")]
    [InlineData("attachments\\aaaaaaaa00000001.txt")]       // backslash
    [InlineData("attachments/AAAA.txt")]                      // not a stored name
    [InlineData("readme.txt")]
    [InlineData("regard.db-wal")]
    [InlineData("/x")]
    [InlineData("C:/x")]
    public async Task Entries_that_regard_never_writes_are_rejected_and_nothing_is_touched(string entry)
    {
        var zip = await GoodZipAsync();
        AddEntry(zip, entry);
        var target = Sub("ziel");
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.RestoreAsync(zip, target));
        Assert.Contains("nicht wiederhergestellt", ex.Message);
        Assert.False(Directory.Exists(target));
        Assert.DoesNotContain(Directory.EnumerateDirectories(_root), d => Path.GetFileName(d).StartsWith("ziel.restore-"));
    }

    [Fact]
    public async Task A_duplicate_entry_is_rejected()
    {
        var zip = await GoodZipAsync();
        AddEntry(zip, "attachments/aaaaaaaa00000001.txt");
        AddEntry(zip, "attachments/aaaaaaaa00000001.txt");
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.RestoreAsync(zip, Sub("ziel")));
        Assert.Contains("mehrfach", ex.Message);
    }

    [Fact]
    public async Task Valid_attachment_entries_and_the_demo_marker_are_accepted()
    {
        var zip = await GoodZipAsync();
        AddEntry(zip, "attachments/aaaaaaaa00000001.txt", "inhalt"u8.ToArray());
        var target = Sub("ziel");
        // the database has no row for it: restore itself does not care (the next backup removes the orphan)
        await BackupService.RestoreAsync(zip, target);
        Assert.Equal("inhalt", File.ReadAllText(Path.Combine(target, "attachments", "aaaaaaaa00000001.txt")));
    }

    // ---- limits ----

    [Fact]
    public void The_default_limits_are_two_gigabytes_and_one_hundred_thousand_entries()
    {
        Assert.Equal(2L * 1024 * 1024 * 1024, BackupService.DefaultRestoreLimits.MaxBytes);
        Assert.Equal(100_000, BackupService.DefaultRestoreLimits.MaxEntries);
    }

    [Fact]
    public async Task Too_many_entries_are_rejected_before_anything_is_extracted()
    {
        var zip = await GoodZipAsync();
        for (var i = 0; i < 5; i++) AddEntry(zip, $"attachments/aaaaaaaa0000000{i}.txt");
        var target = Sub("ziel");
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.RestoreAsync(zip, target, limits: new RestoreLimits(1L << 30, 4)));
        Assert.Contains("Einträge", ex.Message);
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task Too_much_unpacked_data_is_rejected_before_anything_is_extracted()
    {
        var zip = await GoodZipAsync();
        AddEntry(zip, "attachments/aaaaaaaa00000001.bin", new byte[300_000]);
        var target = Sub("ziel");
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.RestoreAsync(zip, target, limits: new RestoreLimits(200_000, 100)));
        Assert.Contains("größer als", ex.Message);
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task A_zip_bomb_with_an_extreme_compression_ratio_is_rejected()
    {
        var zip = Sub("bombe.zip");
        using (var fs = File.Create(zip))
        using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
        using (var s = z.CreateEntry("regard.db", CompressionLevel.SmallestSize).Open())
        {
            var chunk = new byte[1024 * 1024];
            for (var i = 0; i < 250; i++) s.Write(chunk);   // 250 MB of zeros, a few hundred KB zipped
        }
        Assert.True(new FileInfo(zip).Length < 2_000_000);
        var target = Sub("ziel");
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.RestoreAsync(zip, target));
        Assert.Contains("komprimiert", ex.Message);
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task A_backup_never_contains_files_that_a_restore_would_refuse()
    {
        var src = Sub("src-alt");
        var db = RegardDatabase.Open(src);
        File.WriteAllText(Path.Combine(db.AttachmentsDir, "notizen.txt"), "fremde Datei im Anhangordner");
        Directory.CreateDirectory(Path.Combine(db.AttachmentsDir, "unter"));
        File.WriteAllText(Path.Combine(db.AttachmentsDir, "unter", "x.bin"), "x");
        var zip = Sub("b.zip");
        await new BackupService(db).CreateAsync(zip);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        await BackupService.RestoreAsync(zip, Sub("ziel"));   // would throw if the zip held "attachments/notizen.txt"
        Assert.True(DataFolderGuard.IsRegardData(Sub("ziel")));
    }
}
