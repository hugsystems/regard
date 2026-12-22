using System.IO.Compression;
using System.Text.Json;

namespace Regard.Core.Tests;

public class BackupHygieneTests
{
    [Fact]
    public async Task Backup_snapshot_lives_in_the_data_folder_and_is_gone_afterwards_and_nothing_goes_to_the_shared_temp_folder()
    {
        using var env = new TestEnv();
        await env.Contacts.CreateAsync(new Contact { LastName = "Sicherung" });
        var sharedBefore = Directory.GetFiles(Path.GetTempPath(), "regard-backup-*.db").Length;
        var zip = Path.Combine(Path.GetTempPath(), "hyg-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            await new BackupService(env.Db).CreateAsync(zip);
            Assert.True(File.Exists(zip));
            var tmp = Path.Combine(env.Dir, BackupService.TempFolderName);
            Assert.True(!Directory.Exists(tmp) || !Directory.EnumerateFileSystemEntries(tmp).Any(), ".tmp must be empty");
            Assert.Equal(sharedBefore, Directory.GetFiles(Path.GetTempPath(), "regard-backup-*.db").Length);
            using var archive = ZipFile.OpenRead(zip);
            Assert.DoesNotContain(archive.Entries, e => e.FullName.StartsWith(".tmp", StringComparison.Ordinal)); // the snapshot folder is not part of the backup
        }
        finally { File.Delete(zip); }
    }

    [Fact]
    public void Stale_snapshot_files_are_cleaned_but_a_fresh_one_of_a_running_backup_is_left_alone()
    {
        using var env = new TestEnv();
        var tmp = Path.Combine(env.Dir, BackupService.TempFolderName);
        Directory.CreateDirectory(tmp);
        var stale = Path.Combine(tmp, "backup-old.db");
        var fresh = Path.Combine(tmp, "backup-now.db");
        File.WriteAllText(stale, "x"); File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddDays(-2));
        File.WriteAllText(fresh, "x");
        Assert.Equal(1, BackupService.CleanupTemp(env.Dir));
        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(fresh));
    }

    private static string PreRestore(TestEnv env, string stamp)
    {
        var dir = env.Dir + ".pre-restore-" + stamp;
        Directory.CreateDirectory(Path.Combine(dir, "attachments"));
        File.WriteAllText(Path.Combine(dir, "regard.db"), "alt");
        return dir;
    }

    [Fact]
    public void Previous_state_folders_older_than_30_days_are_removed_and_listed()
    {
        using var env = new TestEnv(); // now = 2026-06-10
        var old = PreRestore(env, "20260401-101500");          // 70 days
        var edge = PreRestore(env, "20260512-101500");          // 29 days
        var fresh = PreRestore(env, "20260609-080000");
        var unrelated = env.Dir + "-other-folder";
        Directory.CreateDirectory(unrelated);
        try
        {
            var listed = BackupService.ListPreRestoreFolders(env.Dir);
            Assert.Equal(new[] { old, edge, fresh }, listed.Select(f => f.Path).ToArray());
            Assert.Equal(new DateTime(2026, 4, 1, 10, 15, 0), listed[0].Created.DateTime);

            var dry = BackupService.CleanupPreRestoreFolders(env.Dir, null, env.Time, dryRun: true);
            Assert.Equal(new[] { old }, dry.Select(f => f.Path).ToArray());
            Assert.True(Directory.Exists(old));

            var removed = BackupService.CleanupPreRestoreFolders(env.Dir, null, env.Time);
            Assert.Equal(new[] { old }, removed.Select(f => f.Path).ToArray());
            Assert.False(Directory.Exists(old));
            Assert.True(Directory.Exists(edge));
            Assert.True(Directory.Exists(fresh));
            Assert.True(Directory.Exists(unrelated));

            var all = BackupService.CleanupPreRestoreFolders(env.Dir, TimeSpan.Zero, env.Time);
            Assert.Equal(2, all.Count);
        }
        finally
        {
            foreach (var d in new[] { old, edge, fresh, unrelated }) try { Directory.Delete(d, true); } catch (DirectoryNotFoundException) { }
        }
    }
}

public class PersonExportTests
{
    private static async Task<(long Id, string Zip)> SeedAsync(TestEnv env)
    {
        var id = await env.Contacts.CreateAsync(new Contact
        {
            LastName = "Müller", FirstName = "Eva", Company = "Muster GmbH", StatusCode = "CUS",
            Phones = { new Phone { Number = "0761 123456" } }, Emails = { new Email { Address = "eva@example.com" } },
            Addresses = { new Address { Street = "Weg 1", Zip = "79100", City = "Freiburg" } },
            ContactPersons = { new ContactPerson { Name = "Tom Lang" } }, Tags = { "VIP" },
        });
        await env.Notes.AddAsync(id, "Wichtige Notiz");
        var h = await env.History.AddAsync(new HistoryEntry { ContactId = id, Type = HistoryTypes.Call, OccurredAt = env.Time.GetLocalNow(), Subject = "Anruf wegen Angebot" });
        await env.Attachments.AddAsync(OwnerTypes.History, h, env.WriteFile("angebot.txt", "Angebotsinhalt"));
        await env.Activities.CreateAsync(new Activity { Subject = "Termin vor Ort", Start = env.Time.GetLocalNow().AddDays(2), ContactIds = { id } });
        var zip = env.Dir + "-export.zip";
        return (id, zip);
    }

    [Fact]
    public async Task Zip_contains_contact_json_with_everything_and_the_attachment_files()
    {
        using var env = new TestEnv();
        var (id, zip) = await SeedAsync(env);
        try
        {
            var result = await new PersonExportService(env.Db, env.Time).ExportAsync(id, zip);
            Assert.Equal(1, result.AttachmentFiles);
            Assert.Equal(0, result.MissingAttachments);

            using var archive = ZipFile.OpenRead(zip);
            Assert.Contains(archive.Entries, e => e.FullName == "contact.json");
            var file = Assert.Single(archive.Entries, e => e.FullName.StartsWith("attachments/", StringComparison.Ordinal) && e.Length > 0);
            Assert.EndsWith("angebot.txt", file.FullName);
            using var reader = new StreamReader(file.Open());
            Assert.Equal("Angebotsinhalt", reader.ReadToEnd());

            using var json = JsonDocument.Parse(new StreamReader(archive.GetEntry("contact.json")!.Open()).ReadToEnd());
            var root = json.RootElement;
            var contact = root.GetProperty("contact");
            Assert.Equal("Müller", contact.GetProperty("lastName").GetString());
            Assert.Equal("0761 123456", contact.GetProperty("phones")[0].GetProperty("number").GetString());
            Assert.Equal("eva@example.com", contact.GetProperty("emails")[0].GetProperty("address").GetString());
            Assert.Equal("Freiburg", contact.GetProperty("addresses")[0].GetProperty("city").GetString());
            Assert.Equal("Tom Lang", contact.GetProperty("contactPersons")[0].GetProperty("name").GetString());
            Assert.Equal("VIP", contact.GetProperty("tags")[0].GetString());
            Assert.Equal("Wichtige Notiz", root.GetProperty("notes")[0].GetProperty("text").GetString());
            var hist = root.GetProperty("history")[0];
            Assert.Equal("Anruf wegen Angebot", hist.GetProperty("subject").GetString());
            Assert.Equal(file.FullName, hist.GetProperty("attachments")[0].GetProperty("file").GetString());
            Assert.Equal("Termin vor Ort", root.GetProperty("activities")[0].GetProperty("subject").GetString());
        }
        finally { File.Delete(zip); }
    }

    [Fact]
    public async Task Folder_target_works_and_only_the_requested_person_is_exported()
    {
        using var env = new TestEnv();
        var (id, _) = await SeedAsync(env);
        await env.Contacts.CreateAsync(new Contact { LastName = "Fremd", Company = "Andere AG" });
        var folder = env.Dir + "-export-folder";
        try
        {
            await new PersonExportService(env.Db, env.Time).ExportAsync(id, folder);
            var text = await File.ReadAllTextAsync(Path.Combine(folder, "contact.json"));
            Assert.Contains("Müller", text);                 // readable umlauts, not ü
            Assert.DoesNotContain("Andere AG", text);
            Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(folder)!, ".regard-export-*")); // staging removed
        }
        finally { try { Directory.Delete(folder, true); } catch (DirectoryNotFoundException) { } }
    }

    [Fact]
    public async Task Unknown_contact_and_target_inside_the_data_folder_are_rejected()
    {
        using var env = new TestEnv();
        var (id, _) = await SeedAsync(env);
        var service = new PersonExportService(env.Db, env.Time);
        await Assert.ThrowsAsync<RegardValidationException>(() => service.ExportAsync(9999, env.Dir + "-x.zip"));
        await Assert.ThrowsAsync<RegardValidationException>(() => service.ExportAsync(id, Path.Combine(env.Dir, "export.zip")));
    }

    [Fact]
    public async Task A_missing_attachment_file_is_reported_in_json_not_fatal()
    {
        using var env = new TestEnv();
        var (id, zip) = await SeedAsync(env);
        foreach (var f in Directory.GetFiles(env.Db.AttachmentsDir)) File.Delete(f);
        try
        {
            var result = await new PersonExportService(env.Db, env.Time).ExportAsync(id, zip);
            Assert.Equal(1, result.MissingAttachments);
            using var archive = ZipFile.OpenRead(zip);
            Assert.Contains("\"missing\": true", new StreamReader(archive.GetEntry("contact.json")!.Open()).ReadToEnd());
        }
        finally { File.Delete(zip); }
    }
}
