using Microsoft.Data.Sqlite;
using Regard.Core.Quality;

namespace Regard.Core.Tests;

/// <summary>Attachments, orphan cleanup, unsafe types (R3 code N1, security N4) and the leftovers of merge and purge (code N7, N8).</summary>
public class AttachmentOrphanTests
{
    private static async Task<(long Contact, long History)> ContactWithHistoryAsync(TestEnv env)
    {
        var c = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        var h = await env.History.AddAsync(new HistoryEntry { ContactId = c, Type = HistoryTypes.Note, OccurredAt = env.Time.GetLocalNow(), Subject = "x" });
        return (c, h);
    }

    [Fact]
    public async Task A_copied_attachment_gets_a_fresh_write_time_even_when_the_source_is_years_old()
    {
        using var env = new TestEnv();
        var (_, h) = await ContactWithHistoryAsync(env);
        var source = env.WriteFile("alt.txt", "inhalt");
        File.SetLastWriteTimeUtc(source, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        var att = await env.Attachments.AddAsync(OwnerTypes.History, h, source);

        var stored = File.GetLastWriteTimeUtc(env.Attachments.GetFullPath(att));
        Assert.True(stored > DateTime.UtcNow.AddMinutes(-5), $"write time {stored:o} is not fresh");
    }

    [Fact]
    public async Task A_file_that_was_just_copied_and_has_no_row_yet_survives_the_cleanup_that_every_backup_runs()
    {
        using var env = new TestEnv();
        // the state between File.Copy and INSERT: a file with a valid stored name, old content time reset by the copy, no row
        var name = Guid.NewGuid().ToString("N") + ".txt";
        var path = Path.Combine(env.Db.AttachmentsDir, name);
        File.WriteAllText(path, "wird gerade angehängt");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow);

        using var t = new TempFolder();
        await new BackupService(env.Db).CreateAsync(t.Sub("b.zip"));   // runs the orphan cleanup first
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Cleanup_ignores_files_younger_than_24_hours_and_removes_older_ones_with_a_stored_name()
    {
        using var env = new TestEnv();
        var young = Path.Combine(env.Db.AttachmentsDir, "aaaaaaaa00000001.bin");
        var dayOld = Path.Combine(env.Db.AttachmentsDir, "aaaaaaaa00000002.bin");
        var old = Path.Combine(env.Db.AttachmentsDir, "aaaaaaaa00000003.bin");
        foreach (var f in new[] { young, dayOld, old }) File.WriteAllText(f, "x");
        File.SetLastWriteTimeUtc(young, DateTime.UtcNow.AddHours(-23));
        File.SetLastWriteTimeUtc(dayOld, DateTime.UtcNow.AddHours(-25));
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-30));

        var report = await env.Attachments.CleanupOrphansAsync();

        Assert.Equal(["aaaaaaaa00000002.bin", "aaaaaaaa00000003.bin"], report.OrphanFiles.OrderBy(x => x));
        Assert.True(File.Exists(young));
        Assert.False(File.Exists(dayOld));
        Assert.False(File.Exists(old));
        Assert.Equal(TimeSpan.FromHours(24), AttachmentService.DefaultOrphanAge);
    }

    [Theory]
    [InlineData("notizen.txt")]
    [InlineData("Thumbs.db")]
    [InlineData("AAAAAAAA00000001.BIN")]     // not a name Regard generates (upper case)
    [InlineData("abc.txt")]                   // too short
    [InlineData("aaaaaaaa00000001.verylongext1")]
    public async Task Cleanup_never_touches_files_whose_name_Regard_did_not_generate(string name)
    {
        using var env = new TestEnv();
        var path = Path.Combine(env.Db.AttachmentsDir, name);
        File.WriteAllText(path, "gehört jemand anderem");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-400));

        var report = await env.Attachments.CleanupOrphansAsync(minAge: TimeSpan.Zero);

        Assert.DoesNotContain(name, report.OrphanFiles);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Cleanup_does_not_look_into_sub_folders()
    {
        using var env = new TestEnv();
        var sub = Path.Combine(env.Db.AttachmentsDir, "unter");
        Directory.CreateDirectory(sub);
        var inner = Path.Combine(sub, "aaaaaaaa00000001.bin");
        File.WriteAllText(inner, "x");
        File.SetLastWriteTimeUtc(inner, DateTime.UtcNow.AddDays(-9));
        await env.Attachments.CleanupOrphansAsync(minAge: TimeSpan.Zero);
        Assert.True(File.Exists(inner));
    }

    [Theory]
    [InlineData("seite.html")]
    [InlineData("seite.HTM")]
    [InlineData("bild.svg")]
    [InlineData("a.vbe")]
    [InlineData("a.wsh")]
    [InlineData("a.wsf")]
    [InlineData("addin.xll")]
    [InlineData("verbindung.rdp")]
    [InlineData("a.msc")]
    [InlineData("skript.py")]
    [InlineData("skript.pyw")]
    [InlineData("a.ps1xml")]
    [InlineData("a.psc1")]
    [InlineData("link.url")]
    [InlineData("a.website")]
    [InlineData("a.appref-ms")]
    [InlineData("start.jnlp")]
    [InlineData("setup.exe.")]
    public void The_unsafe_extension_list_covers_the_types_from_the_review(string name)
    {
        Assert.True(AttachmentService.IsPotentiallyUnsafe(name));
    }

    [Theory]
    [InlineData("angebot.pdf")]
    [InlineData("liste.xlsx")]
    [InlineData("brief.docx")]
    [InlineData("foto.jpg")]
    [InlineData("notiz.txt")]
    [InlineData("html")]
    public void Normal_documents_are_not_flagged(string name)
    {
        Assert.False(AttachmentService.IsPotentiallyUnsafe(name));
    }

    // ---- merge leftovers ----

    private static async Task<long> FtsRowsAsync(RegardDatabase db, long contactId)
    {
        await using var conn = await db.OpenConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM contact_fts WHERE rowid=@id";
        cmd.Parameters.AddWithValue("@id", contactId);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    [Fact]
    public async Task After_a_merge_the_search_rows_of_the_merged_contacts_are_gone_and_come_back_on_restore()
    {
        using var env = new TestEnv();
        var keep = await env.Contacts.CreateAsync(new Contact { LastName = "Behalten", FirstName = "Anna" });
        var gone = await env.Contacts.CreateAsync(new Contact { LastName = "Zusammengefuehrt", FirstName = "Anna", Emails = { new Email { Address = "anna@x.example.org" } } });
        Assert.Equal(1, await FtsRowsAsync(env.Db, gone));

        await new ContactMergeService(env.Db, env.Time).MergeAsync(new MergePlan(keep, [gone], new Dictionary<string, long>()));

        Assert.Equal(0, await FtsRowsAsync(env.Db, gone));
        Assert.Equal(1, await FtsRowsAsync(env.Db, keep));
        Assert.Empty(await env.Search.SearchAsync(new ContactQuery { QuickText = "Zusammengefuehrt" }));
        Assert.Contains(await env.Search.SearchAsync(new ContactQuery { QuickText = "anna@x.example.org" }), r => r.Id == keep);   // its email lives on at the kept contact

        await env.Contacts.RestoreAsync(gone);   // from the recycle bin
        Assert.Equal(1, await FtsRowsAsync(env.Db, gone));
        Assert.Contains(await env.Search.SearchAsync(new ContactQuery { QuickText = "Zusammengefuehrt" }), r => r.Id == gone);
    }

    // ---- purge: the checkpoint result is read ----

    [Fact]
    public async Task The_checkpoint_reports_busy_while_another_connection_reads_and_succeeds_afterwards()
    {
        using var env = new TestEnv();
        await env.Contacts.CreateAsync(new Contact { LastName = "Eins" });

        await using var reader = await env.Db.OpenConnectionAsync();
        await using (var begin = reader.CreateCommand())
        {
            begin.CommandText = "BEGIN; SELECT COUNT(*) FROM contact;";   // holds a read snapshot
            await begin.ExecuteScalarAsync();
        }
        await env.Contacts.CreateAsync(new Contact { LastName = "Zwei" });   // new WAL frames behind the reader's snapshot

        await using var writer = await env.Db.OpenConnectionAsync();
        await using (var timeout = writer.CreateCommand())
        {
            timeout.CommandText = "PRAGMA busy_timeout = 0";
            await timeout.ExecuteNonQueryAsync();
        }
        Assert.False(await SecureStorage.CheckpointAsync(writer, attempts: 2, delayMs: 10));

        await using (var end = reader.CreateCommand())
        {
            end.CommandText = "COMMIT";
            await end.ExecuteNonQueryAsync();
        }
        Assert.True(await SecureStorage.CheckpointAsync(writer, attempts: 2, delayMs: 10));
    }

    [Fact]
    public async Task Purge_leaves_no_wal_file_with_the_deleted_text_when_nobody_else_is_reading()
    {
        using var env = new TestEnv();
        var id = await env.Contacts.CreateAsync(new Contact { LastName = "Loeschmich-Marker-7731" });
        await env.Contacts.DeleteAsync(id);
        await env.Contacts.PurgeAsync(id);
        SqliteConnection.ClearAllPools();
        var wal = env.Db.DatabasePath + "-wal";
        Assert.True(!File.Exists(wal) || new FileInfo(wal).Length == 0);
        Assert.DoesNotContain("Loeschmich-Marker-7731", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(env.Db.DatabasePath)));
    }
}
