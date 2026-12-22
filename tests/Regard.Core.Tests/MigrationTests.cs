using Microsoft.Data.Sqlite;

namespace Regard.Core.Tests;

/// <summary>
/// Migrations from real earlier schema versions: <c>Fixtures\golden-v2.db</c> and <c>golden-v3.db</c> are demo data (fixed seed, 60 contacts,
/// no real data) written by the code of the time. Version 4 rebuilds five tables to get AUTOINCREMENT; nothing may be lost on the way.
/// </summary>
public class MigrationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "regard-migration-" + Guid.NewGuid().ToString("N"));

    public MigrationTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private string Install(string fixture)
    {
        var dir = Path.Combine(_dir, fixture.Replace(".db", ""));
        Directory.CreateDirectory(dir);
        File.Copy(Fixture(fixture), Path.Combine(dir, "regard.db"));
        return dir;
    }

    private static SqliteConnection Raw(string dir)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(dir, "regard.db"), Pooling = false }.ToString());
        c.Open();
        return c;
    }

    private static long Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static List<long> Ids(SqliteConnection c, string table)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT id FROM {table} ORDER BY id";
        using var r = cmd.ExecuteReader();
        var list = new List<long>();
        while (r.Read()) list.Add(r.GetInt64(0));
        return list;
    }

    private static readonly string[] Tables =
        ["contact", "history", "activity", "note", "attachment", "phone", "email", "address", "contact_person", "tag", "contact_tag", "activity_contact", "saved_search", "status", "meta"];

    private static readonly string[] AutoIncrementTables = ["contact", "history", "activity", "note", "attachment"];

    [Fact]
    public void The_fixtures_are_what_they_claim_to_be()
    {
        foreach (var (file, version) in new[] { ("golden-v2.db", 2L), ("golden-v3.db", 3L) })
        {
            var dir = Install(file);
            using var c = Raw(dir);
            Assert.Equal(version, Scalar(c, "PRAGMA user_version"));
            Assert.Equal(60, Scalar(c, "SELECT COUNT(*) FROM contact"));
            Assert.True(Scalar(c, "SELECT COUNT(*) FROM history") > 100);
            Assert.True(Scalar(c, "SELECT COUNT(*) FROM activity") >= 5);
            Assert.Equal(1, Scalar(c, "SELECT COUNT(*) FROM meta WHERE key='demo'"));   // demo data, flagged
            Assert.Equal(version == 3 ? 1 : 0, Scalar(c, "SELECT COUNT(*) FROM sqlite_master WHERE name='quality_ignore'"));
            Assert.Equal(0, Scalar(c, "SELECT COUNT(*) FROM sqlite_master WHERE sql LIKE '%AUTOINCREMENT%'"));
        }
    }

    [Theory]
    [InlineData("golden-v2.db")]
    [InlineData("golden-v3.db")]
    public void Migrating_a_golden_database_keeps_every_row_and_id_and_is_consistent(string fixture)
    {
        var dir = Install(fixture);
        var before = new Dictionary<string, long>();
        var idsBefore = new Dictionary<string, List<long>>();
        using (var c = Raw(dir))
        {
            foreach (var t in Tables) before[t] = Scalar(c, $"SELECT COUNT(*) FROM {t}");
            foreach (var t in AutoIncrementTables) idsBefore[t] = Ids(c, t);
        }
        SqliteConnection.ClearAllPools();

        var db = RegardDatabase.Open(dir);
        SqliteConnection.ClearAllPools();

        using var after = Raw(dir);
        Assert.Equal(RegardDatabase.CurrentSchemaVersion, (int)Scalar(after, "PRAGMA user_version"));
        foreach (var t in Tables) Assert.Equal(before[t], Scalar(after, $"SELECT COUNT(*) FROM {t}"));
        foreach (var t in AutoIncrementTables) Assert.Equal(idsBefore[t], Ids(after, t));
        Assert.Equal(0, Scalar(after, "SELECT COUNT(*) FROM pragma_foreign_key_check"));
        using (var cmd = after.CreateCommand())
        {
            cmd.CommandText = "PRAGMA integrity_check";
            Assert.Equal("ok", (string)cmd.ExecuteScalar()!);
        }
        foreach (var t in AutoIncrementTables)
        {
            Assert.Equal(1, Scalar(after, $"SELECT COUNT(*) FROM sqlite_master WHERE name='{t}' AND sql LIKE '%AUTOINCREMENT%'"));
            // the counter starts at the highest id, so nothing that exists is ever handed out again
            Assert.Equal(idsBefore[t].Max(), Scalar(after, $"SELECT seq FROM sqlite_sequence WHERE name='{t}'"));
        }
        foreach (var ix in new[] { "ix_contact_deleted", "ix_contact_status", "ix_activity_start", "ix_history_contact", "ix_note_contact", "ix_attachment_owner", "ix_attachment_stored" })
            Assert.Equal(1, Scalar(after, $"SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name='{ix}'"));
        Assert.Equal(1, Scalar(after, "SELECT COUNT(*) FROM sqlite_master WHERE name='duplicate_ignore'"));
        Assert.Equal(1, Scalar(after, "SELECT COUNT(*) FROM sqlite_master WHERE name='quality_ignore'"));
        Assert.NotNull(db);
    }

    [Fact]
    public async Task A_migrated_database_works_search_cascade_and_ignore_tables_included()
    {
        var dir = Install("golden-v3.db");
        string lastName;
        long firstId;
        using (var c = Raw(dir))
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT id, last_name FROM contact WHERE last_name IS NOT NULL ORDER BY id LIMIT 1";
            using var r = cmd.ExecuteReader();
            r.Read();
            firstId = r.GetInt64(0);
            lastName = r.GetString(1);
            r.Close();
            using var ins = c.CreateCommand();
            ins.CommandText = $"INSERT INTO quality_ignore(contact_id,kind,created_at) VALUES({firstId},'MissingEmail','2026-06-10T10:00:00+02:00')";
            ins.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        var db = RegardDatabase.Open(dir);
        var hits = await new ContactSearch(db).SearchAsync(new ContactQuery { QuickText = lastName });
        Assert.Contains(hits, h => h.Id == firstId);                                     // the search index survived the rebuild
        var quality = new Regard.Core.Quality.DataQualityService(db);
        var ignored = Assert.Single(await quality.ListIgnoredAsync());                  // a row of the old table is still there
        Assert.Equal(firstId, ignored.ContactId);

        // foreign keys still cascade: purging a contact removes its phones, history and the ignore row
        var contacts = new ContactService(db);
        await contacts.DeleteAsync(firstId);
        await contacts.PurgeAsync(firstId);
        SqliteConnection.ClearAllPools();
        using var after = Raw(dir);
        Assert.Equal(0, Scalar(after, $"SELECT COUNT(*) FROM phone WHERE contact_id={firstId}"));
        Assert.Equal(0, Scalar(after, $"SELECT COUNT(*) FROM history WHERE contact_id={firstId}"));
        Assert.Equal(0, Scalar(after, $"SELECT COUNT(*) FROM quality_ignore WHERE contact_id={firstId}"));
        Assert.Equal(0, Scalar(after, "SELECT COUNT(*) FROM pragma_foreign_key_check"));
    }

    [Theory]
    [InlineData("golden-v2.db")]
    [InlineData("golden-v3.db")]
    [InlineData(null)]   // a new database
    public async Task Ids_are_not_reused_after_a_purge(string? fixture)
    {
        var dir = fixture == null ? Path.Combine(_dir, "neu") : Install(fixture);
        var db = RegardDatabase.Open(dir);
        var contacts = new ContactService(db);
        var history = new HistoryService(db);
        var notes = new NoteService(db);
        var activities = new ActivityService(db);

        var c1 = await contacts.CreateAsync(new Contact { LastName = "Zuletzt" });
        var h1 = await history.AddAsync(new HistoryEntry { ContactId = c1, Type = HistoryTypes.Call, OccurredAt = TestClock.Now, Subject = "x" });
        var n1 = await notes.AddAsync(c1, "Notiz");
        var a1 = await activities.CreateAsync(new Activity { Type = ActivityTypes.Task, Subject = "T", Start = TestClock.Now, ContactIds = { c1 } });
        var att1 = await new AttachmentService(db).AddAsync(OwnerTypes.History, h1, WriteFile(dir));

        await contacts.DeleteAsync(c1);
        await contacts.PurgeAsync(c1);     // removes the contact, its history, note, activity and attachment

        var c2 = await contacts.CreateAsync(new Contact { LastName = "Danach" });
        var h2 = await history.AddAsync(new HistoryEntry { ContactId = c2, Type = HistoryTypes.Call, OccurredAt = TestClock.Now, Subject = "y" });
        var n2 = await notes.AddAsync(c2, "Notiz 2");
        var a2 = await activities.CreateAsync(new Activity { Type = ActivityTypes.Task, Subject = "T2", Start = TestClock.Now, ContactIds = { c2 } });
        var att2 = await new AttachmentService(db).AddAsync(OwnerTypes.History, h2, WriteFile(dir));

        Assert.True(c2 > c1, "contact id reused");
        Assert.True(h2 > h1, "history id reused");
        Assert.True(n2 > n1, "note id reused");
        Assert.True(a2 > a1, "activity id reused");
        Assert.True(att2.Id > att1.Id, "attachment id reused");
    }

    private static string WriteFile(string dir)
    {
        var path = Path.Combine(dir, "src-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, "anhang");
        return path;
    }

    [Fact]
    public void Opening_a_migrated_database_again_changes_nothing()
    {
        var dir = Install("golden-v3.db");
        RegardDatabase.Open(dir);
        SqliteConnection.ClearAllPools();
        string schema1;
        using (var c = Raw(dir)) schema1 = Schema(c);
        RegardDatabase.Open(dir);
        SqliteConnection.ClearAllPools();
        using var c2 = Raw(dir);
        Assert.Equal(schema1, Schema(c2));
    }

    private static string Schema(SqliteConnection c)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT name || ':' || COALESCE(sql,'') FROM sqlite_master ORDER BY name";
        using var r = cmd.ExecuteReader();
        var parts = new List<string>();
        while (r.Read()) parts.Add(r.GetString(0));
        return string.Join("\n", parts);
    }

    [Fact]
    public void A_row_that_was_already_dangling_does_not_stop_the_migration_and_is_not_touched()
    {
        var dir = Install("golden-v3.db");
        using (var c = Raw(dir))
        {
            // a history row of a contact that does not exist: foreign keys were off when it got there
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA foreign_keys=OFF; INSERT INTO history(contact_id,type,occurred_at,subject,created_at) VALUES(99999,'Anruf','2026-01-01T10:00:00+01:00','lose Zeile','2026-01-01T10:00:00+01:00')";
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        RegardDatabase.Open(dir);
        SqliteConnection.ClearAllPools();
        using var after = Raw(dir);
        Assert.Equal(RegardDatabase.CurrentSchemaVersion, (int)Scalar(after, "PRAGMA user_version"));
        Assert.Equal(1, Scalar(after, "SELECT COUNT(*) FROM history WHERE subject='lose Zeile'"));
    }

    private static List<string> Distinct(SqliteConnection c, string table, string column)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT DISTINCT {column} FROM {table} WHERE {column} IS NOT NULL ORDER BY 1";
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }

    [Theory]
    [InlineData("golden-v2.db")]
    [InlineData("golden-v3.db")]
    public void Migration_turns_the_german_words_into_keys_and_adds_status_keys_and_duplicate_keys(string fixture)
    {
        var dir = Install(fixture);
        using (var c = Raw(dir))
        {
            Assert.Contains("Anruf", Distinct(c, "history", "type"));          // the fixture really holds the old German words
            Assert.Contains("Mobil", Distinct(c, "phone", "kind"));
            Assert.Contains("Normal", Distinct(c, "activity", "priority"));
        }
        SqliteConnection.ClearAllPools();

        RegardDatabase.Open(dir);
        SqliteConnection.ClearAllPools();

        using var after = Raw(dir);
        Assert.All(Distinct(after, "history", "type"), t => Assert.Contains(t, HistoryTypes.All));
        Assert.All(Distinct(after, "activity", "type"), t => Assert.Contains(t, ActivityTypes.All));
        Assert.All(Distinct(after, "activity", "priority"), t => Assert.Contains(t, Priorities.All));
        Assert.All(Distinct(after, "phone", "kind"), t => Assert.Contains(t, PhoneKinds.All));
        Assert.All(Distinct(after, "email", "kind"), t => Assert.Contains(t, EmailKinds.All));
        Assert.All(Distinct(after, "address", "kind"), t => Assert.Contains(t, AddressKinds.All));

        // built-in statuses (code and English label of the seed) got their key, nothing was renamed
        Assert.Equal(new[] { "customer", "partner", "other", "prospect", "supplier" }.OrderBy(x => x), Distinct(after, "status", "builtin_key"));
        Assert.Equal("Customer", Convert.ToString(ScalarText(after, "SELECT label FROM status WHERE code='CUS'")));

        // the label table (migration 9): the built-in labels, business as default, and every kind that contacts store is a label of its list
        Assert.Equal(11, Scalar(after, "SELECT COUNT(*) FROM labels"));
        Assert.Equal(3, Scalar(after, "SELECT COUNT(*) FROM labels WHERE is_default=1 AND key='business'"));
        Assert.Equal(0, Scalar(after, "SELECT COUNT(*) FROM phone WHERE kind NOT IN (SELECT key FROM labels WHERE category='phone')"));
        Assert.Equal(0, Scalar(after, "SELECT COUNT(*) FROM email WHERE kind NOT IN (SELECT key FROM labels WHERE category='email')"));
        Assert.Equal(0, Scalar(after, "SELECT COUNT(*) FROM address WHERE kind NOT IN (SELECT key FROM labels WHERE category='address')"));

        // the duplicate keys exist for every contact
        Assert.Equal(Scalar(after, "SELECT COUNT(*) FROM contact"), Scalar(after, "SELECT COUNT(*) FROM contact_key"));
        Assert.True(Scalar(after, "SELECT COUNT(*) FROM contact_key WHERE company_key <> ''") > 50);
    }

    private static string? ScalarText(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar() as string;
    }

    [Fact]
    public void A_status_the_user_renamed_gets_no_key_and_free_text_is_never_touched()
    {
        var dir = Install("golden-v3.db");
        using (var c = Raw(dir))
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                UPDATE status SET label='VIP client' WHERE code='CUS';
                INSERT INTO status(code,label,color,sort) VALUES('MYOWN','Anruf','#112233',9);
                UPDATE contact SET company='Anruf GmbH' WHERE id=(SELECT MIN(id) FROM contact);
                INSERT INTO history(contact_id,type,occurred_at,subject,created_at) VALUES((SELECT MIN(id) FROM contact),'Anruf','2026-01-01T10:00:00+01:00','Anruf','2026-01-01T10:00:00+01:00');
                """;
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        RegardDatabase.Open(dir);
        SqliteConnection.ClearAllPools();

        using var after = Raw(dir);
        Assert.Null(ScalarText(after, "SELECT builtin_key FROM status WHERE code='CUS'"));            // renamed: shown as the user wrote it
        Assert.Equal("prospect", ScalarText(after, "SELECT builtin_key FROM status WHERE code='PRO'"));
        Assert.Null(ScalarText(after, "SELECT builtin_key FROM status WHERE code='MYOWN'"));
        Assert.Equal("Anruf", ScalarText(after, "SELECT label FROM status WHERE code='MYOWN'"));      // user data is not translated
        Assert.Equal("Anruf GmbH", ScalarText(after, "SELECT company FROM contact WHERE id=(SELECT MIN(id) FROM contact)"));
        Assert.Equal("Anruf", ScalarText(after, "SELECT subject FROM history WHERE subject='Anruf'"));  // the subject stays ...
        Assert.Equal("call", ScalarText(after, "SELECT type FROM history WHERE subject='Anruf'"));      // ... the type became the key
    }

    [Fact]
    public void Running_the_newer_migrations_again_on_a_migrated_database_changes_nothing_and_does_not_fail()
    {
        var dir = Install("golden-v3.db");
        RegardDatabase.Open(dir);
        SqliteConnection.ClearAllPools();
        using (var c = Raw(dir))
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA user_version = 5";    // pretend 6, 7 and 8 never ran
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        RegardDatabase.Open(dir);
        SqliteConnection.ClearAllPools();
        using var after = Raw(dir);
        Assert.Equal(RegardDatabase.CurrentSchemaVersion, (int)Scalar(after, "PRAGMA user_version"));
        Assert.Equal(Scalar(after, "SELECT COUNT(*) FROM contact"), Scalar(after, "SELECT COUNT(*) FROM contact_key"));
        Assert.Contains("call", Distinct(after, "history", "type"));
    }
}
