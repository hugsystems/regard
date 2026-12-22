using System.Text;

namespace Regard.Core.Tests;

/// <summary>Permanent delete must remove the text from regard.db and its WAL file, not only from the tables (GDPR Art. 17).</summary>
public class SecureDeleteTests
{
    private static readonly string[] Markers =
    [
        "zzpurgefirmaqx", "zzpurgenachnamekw", "zzpurgemailrt", "zzpurgenotizvb", "zzpurgeverlaufhp", "zzpurgetaskjm", "zzpurgetagdn",
    ];

    private static bool FileContains(string path, string marker)
    {
        if (!File.Exists(path)) return false;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        var bytes = ms.ToArray();
        // text is stored as UTF-8; the full-text index stores lower case, UTF-16 would be a different encoding that SQLite does not use here
        return Contains(bytes, Encoding.UTF8.GetBytes(marker)) || Contains(bytes, Encoding.UTF8.GetBytes(marker.ToUpperInvariant()));
    }

    private static bool Contains(byte[] haystack, byte[] needle)
    {
        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            var j = 0;
            while (j < needle.Length && haystack[i + j] == needle[j]) j++;
            if (j == needle.Length) return true;
        }
        return false;
    }

    private static IEnumerable<string> StoreFiles(TestEnv env) =>
        new[] { env.Db.DatabasePath, env.Db.DatabasePath + "-wal" };

    private static async Task<long> CreateMarkedContactAsync(TestEnv env)
    {
        var id = await env.Contacts.CreateAsync(new Contact
        {
            LastName = Markers[1], Company = Markers[0], Emails = { new Email { Address = Markers[2] + "@example.com" } }, Tags = { Markers[6] },
        });
        await env.Notes.AddAsync(id, "Text mit " + Markers[3]);
        await env.History.AddAsync(new HistoryEntry { ContactId = id, Type = HistoryTypes.Call, OccurredAt = env.Time.GetLocalNow(), Subject = Markers[4] });
        await env.Activities.CreateAsync(new Activity { Subject = Markers[5], Start = env.Time.GetLocalNow().AddDays(1), ContactIds = { id } });
        return id;
    }

    [Fact]
    public async Task Purge_removes_all_text_of_the_contact_from_the_database_bytes()
    {
        using var env = new TestEnv();
        var id = await CreateMarkedContactAsync(env);
        // keep another contact alive so the file does not simply shrink to nothing
        await env.Contacts.CreateAsync(new Contact { LastName = "Bleibt", Company = "Andere Firma" });

        Assert.All(Markers, m => Assert.True(StoreFiles(env).Any(f => FileContains(f, m)), "precondition: " + m + " is stored"));

        await env.Contacts.DeleteAsync(id);
        await env.Contacts.PurgeAsync(id);

        foreach (var marker in Markers)
            foreach (var file in StoreFiles(env))
                Assert.False(FileContains(file, marker), $"{marker} still found in {Path.GetFileName(file)}");
        Assert.NotEmpty(await env.Search.SearchAsync(new ContactQuery { QuickText = "Bleibt" }));
        Assert.Empty(await env.Search.SearchAsync(new ContactQuery { QuickText = Markers[3], DeletedOnly = true }));
    }

    [Fact]
    public async Task Emptying_the_recycle_bin_removes_the_text_of_all_purged_contacts()
    {
        using var env = new TestEnv();
        var id = await CreateMarkedContactAsync(env);
        await env.Contacts.DeleteAsync(id);
        Assert.Equal(1, await env.Contacts.PurgeAllDeletedAsync());
        foreach (var marker in Markers)
            foreach (var file in StoreFiles(env))
                Assert.False(FileContains(file, marker), $"{marker} still found in {Path.GetFileName(file)}");
    }

    [Fact]
    public async Task Soft_delete_keeps_the_data_restorable()
    {
        using var env = new TestEnv();
        var id = await CreateMarkedContactAsync(env);
        await env.Contacts.DeleteAsync(id);
        await env.Contacts.RestoreAsync(id);
        var hits = await env.Search.SearchAsync(new ContactQuery { QuickText = Markers[3] });
        Assert.Single(hits);
        Assert.Single(await env.History.GetForContactAsync(id), h => h.Subject == Markers[4]);
    }
}
