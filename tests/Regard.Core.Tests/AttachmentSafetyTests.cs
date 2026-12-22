using System.IO.Compression;
using Microsoft.Data.Sqlite;

namespace Regard.Core.Tests;

/// <summary>A manipulated database or backup must never make Regard touch files outside attachments\.</summary>
public class AttachmentSafetyTests
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // these tests check the German texts

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef", true)]
    [InlineData("0123456789abcdef0123456789abcdef.pdf", true)]
    [InlineData("0123456789abcdef0123456789abcdef.DOCX", true)]
    [InlineData("abcdef12", true)]
    [InlineData("abcdef1", false)]                          // too short
    [InlineData("0123456789abcdef0123456789abcdef.", false)]
    [InlineData("0123456789abcdef0123456789abcdef.tar.gz", false)]
    [InlineData("0123456789abcdef0123456789abcdef.p_f", false)]
    [InlineData("0123456789ABCDEF0123456789abcdef", false)]  // generated names are lower case
    [InlineData("..\\evil.txt", false)]
    [InlineData("../evil.txt", false)]
    [InlineData("C:\\Windows\\win.ini", false)]
    [InlineData("\\\\server\\share\\x", false)]
    [InlineData("sub\\0123456789abcdef", false)]
    [InlineData("0123456789abcdef\n", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Stored_name_pattern(string? name, bool valid) => Assert.Equal(valid, AttachmentPaths.IsValidStoredName(name));

    [Fact]
    public void Resolve_stays_inside_the_attachments_folder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "att-root");
        var ok = AttachmentPaths.Resolve(dir, "0123456789abcdef0123456789abcdef.pdf");
        Assert.Equal(Path.Combine(Path.GetFullPath(dir), "0123456789abcdef0123456789abcdef.pdf"), ok);
        Assert.Throws<InvalidDataException>(() => AttachmentPaths.Resolve(dir, "..\\x"));
        Assert.Null(AttachmentPaths.TryResolve(dir, "C:\\x\\y.txt"));
    }

    [Theory]
    [InlineData("report.PDF", ".pdf")]
    [InlineData("archive.tar.gz", ".gz")]
    [InlineData("weird.v2_final", "")]
    [InlineData("noext", "")]
    [InlineData("name.ex e", "")]
    public void Generated_extension_always_fits_the_pattern(string fileName, string expected)
    {
        Assert.Equal(expected, AttachmentPaths.StoredExtension(fileName));
        Assert.True(AttachmentPaths.IsValidStoredName(Guid.NewGuid().ToString("N") + AttachmentPaths.StoredExtension(fileName)));
    }

    private static async Task SetStoredNameAsync(TestEnv env, long attachmentId, string name)
    {
        await using var conn = await env.Db.OpenConnectionAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE attachment SET stored_name=$n WHERE id=$i";
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$i", attachmentId);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<(long Contact, Attachment Att)> ContactWithAttachmentAsync(TestEnv env)
    {
        var id = await env.Contacts.CreateAsync(new Contact { LastName = "Anhang" });
        var h = await env.History.AddAsync(new HistoryEntry { ContactId = id, Type = HistoryTypes.Note, OccurredAt = env.Time.GetLocalNow(), Subject = "mit Datei" });
        return (id, await env.Attachments.AddAsync(OwnerTypes.History, h, env.WriteFile("datei.txt", "inhalt")));
    }

    [Theory]
    [InlineData("ABSOLUTE")]
    [InlineData("..\\canary.txt")]
    public async Task Manipulated_stored_name_cannot_open_or_delete_foreign_files(string kind)
    {
        using var env = new TestEnv();
        var (contact, att) = await ContactWithAttachmentAsync(env);
        var canary = Path.Combine(env.Dir, "canary.txt");
        await File.WriteAllTextAsync(canary, "darf nicht gelöscht werden");
        var evil = kind == "ABSOLUTE" ? canary : "..\\canary.txt"; // relative to attachments\ this is <data>\canary.txt
        await SetStoredNameAsync(env, att.Id, evil);

        var tampered = (await env.Attachments.GetAsync(att.Id))!;
        Assert.Throws<InvalidDataException>(() => env.Attachments.GetFullPath(tampered));

        await env.Attachments.DeleteAsync(att.Id);                 // "attach remove"
        Assert.True(File.Exists(canary));

        var (c2, att2) = await ContactWithAttachmentAsync(env);
        await SetStoredNameAsync(env, att2.Id, evil);
        await env.Contacts.DeleteAsync(c2);
        await env.Contacts.PurgeAsync(c2);                         // purge removes the files of the contact
        Assert.True(File.Exists(canary));

        var report = await env.Attachments.CleanupOrphansAsync(dryRun: true);
        Assert.True(File.Exists(canary));
        Assert.NotNull(report);
    }

    [Fact]
    public async Task Cleanup_reports_a_tampered_row_as_missing_and_never_deletes_through_it()
    {
        using var env = new TestEnv();
        var (_, att) = await ContactWithAttachmentAsync(env);
        await SetStoredNameAsync(env, att.Id, "..\\..\\x.txt");
        var report = await env.Attachments.CleanupOrphansAsync(dryRun: true, minAge: TimeSpan.Zero);
        Assert.Contains(report.MissingFiles, a => a.Id == att.Id);
    }

    [Fact]
    public async Task Restore_rejects_a_backup_whose_database_has_a_path_as_stored_name()
    {
        using var env = new TestEnv();
        await ContactWithAttachmentAsync(env);
        var good = Path.Combine(Path.GetTempPath(), "att-good-" + Guid.NewGuid().ToString("N") + ".zip");
        var bad = Path.Combine(Path.GetTempPath(), "att-bad-" + Guid.NewGuid().ToString("N") + ".zip");
        var target = Path.Combine(Path.GetTempPath(), "att-target-" + Guid.NewGuid().ToString("N"));
        var work = Path.Combine(Path.GetTempPath(), "att-work-" + Guid.NewGuid().ToString("N"));
        try
        {
            await new BackupService(env.Db).CreateAsync(good);
            Directory.CreateDirectory(work);
            ZipFile.ExtractToDirectory(good, work);
            await using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(work, "regard.db"), Pooling = false }.ToString()))
            {
                await conn.OpenAsync();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "UPDATE attachment SET stored_name='C:\\Windows\\win.ini'";
                await cmd.ExecuteNonQueryAsync();
            }
            ZipFile.CreateFromDirectory(work, bad);

            var ex = await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.RestoreAsync(bad, target));
            Assert.Contains("Anhangsnamen", ex.Message);
            Assert.False(Directory.Exists(target));

            await BackupService.RestoreAsync(good, target); // the untampered backup still restores
            Assert.True(File.Exists(Path.Combine(target, "regard.db")));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var f in new[] { good, bad }) try { File.Delete(f); } catch (IOException) { }
            foreach (var d in new[] { target, work }) try { Directory.Delete(d, true); } catch (IOException) { }
        }
    }

    [Theory]
    [InlineData("a.docm")] [InlineData("a.XLSM")] [InlineData("a.pptm")] [InlineData("a.dotm")] [InlineData("a.iso")] [InlineData("a.img")]
    [InlineData("a.vhd")] [InlineData("a.vhdx")] [InlineData("a.msix")] [InlineData("a.appx")] [InlineData("a.appinstaller")] [InlineData("a.chm")]
    [InlineData("a.dll")] [InlineData("a.sys")] [InlineData("a.scf")] [InlineData("a.library-ms")] [InlineData("a.settingcontent-ms")]
    [InlineData("a.application")] [InlineData("a.gadget")] [InlineData("a.msp")] [InlineData("a.mst")] [InlineData("setup.exe.")]
    public void Extended_unsafe_extension_list(string name) => Assert.True(AttachmentService.IsPotentiallyUnsafe(name));

    [Theory]
    [InlineData("a.docx")] [InlineData("a.pdf")] [InlineData("a.xlsx")] [InlineData("a.txt")] [InlineData("a")]
    public void Normal_documents_are_not_flagged(string name) => Assert.False(AttachmentService.IsPotentiallyUnsafe(name));
}
