using Microsoft.Data.Sqlite;
using Regard.Core.Data;
using Regard.Core.Export;
using Regard.Core.Search;
using Regard.Localization;

namespace Regard.Core.Tests;

/// <summary>W8: configurable labels (kinds) of phone numbers, email addresses and addresses, with defaults and user-defined entries.</summary>
public class LabelServiceTests
{
    private static LabelService Service(TestEnv env) => new(env.Db);

    [Fact]
    public async Task A_new_database_has_the_built_in_labels_with_business_as_default()
    {
        using var env = new TestEnv();
        var svc = Service(env);
        Assert.Equal(["business", "mobile", "fax", "private", "central"], (await svc.ListAsync(LabelCategories.Phone)).Select(l => l.Key));
        Assert.Equal(["business", "private"], (await svc.ListAsync(LabelCategories.Email)).Select(l => l.Key));
        Assert.Equal(["business", "private", "invoice", "delivery"], (await svc.ListAsync(LabelCategories.Address)).Select(l => l.Key));
        foreach (var category in LabelCategories.All)
        {
            Assert.Equal("business", await svc.DefaultKeyAsync(category));
            Assert.All(await svc.ListAsync(category), l => Assert.True(l.IsBuiltin));
        }
    }

    [Fact]
    public void The_seed_of_the_migration_has_the_english_words_of_the_string_table()
    {
        using var env = new TestEnv();
        using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = env.Db.DatabasePath, Pooling = false }.ToString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT category, builtin_key, label FROM labels";
        using var r = cmd.ExecuteReader();
        var n = 0;
        while (r.Read())
        {
            n++;
            var prefix = r.GetString(0) switch { "phone" => "Phone.Kind.", "email" => "Email.Kind.", _ => "Address.Kind." };
            Assert.Equal(Loc.Get(prefix + r.GetString(1), System.Globalization.CultureInfo.GetCultureInfo("en")), r.GetString(2));
        }
        Assert.Equal(11, n);
    }

    [Fact]
    public async Task Built_in_labels_show_the_language_of_the_user_until_they_are_renamed()
    {
        using var env = new TestEnv();
        var svc = Service(env);
        using (Loc.Scope("en")) Assert.Equal("Mobile", (await svc.ListAsync(LabelCategories.Phone)).Single(l => l.Key == "mobile").DisplayLabel);
        using (Loc.Scope("de")) Assert.Equal("Mobil", (await svc.ListAsync(LabelCategories.Phone)).Single(l => l.Key == "mobile").DisplayLabel);
        await svc.RenameAsync(LabelCategories.Phone, "mobile", "Cell");
        using (Loc.Scope("de"))
        {
            var renamed = (await svc.ListAsync(LabelCategories.Phone)).Single(l => l.Key == "mobile");
            Assert.Equal("Cell", renamed.DisplayLabel);
            Assert.Equal("mobile", renamed.Key);   // stored values on the contacts stay as they are
        }
    }

    [Fact]
    public async Task Add_creates_a_stable_custom_key_and_validates()
    {
        using var env = new TestEnv();
        var svc = Service(env);
        var added = await svc.AddAsync(LabelCategories.Phone, "  Home office ");
        Assert.Matches("^custom-[0-9]+$", added.Key);
        Assert.Equal("Home office", added.Label);
        Assert.False(added.IsBuiltin);
        Assert.Equal(6, (await svc.ListAsync(LabelCategories.Phone)).Count);
        Assert.Equal(added.Key, (await svc.ListAsync(LabelCategories.Phone)).Last().Key);   // new labels go to the end

        Assert.Equal("Label.Error.Empty", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.AddAsync(LabelCategories.Phone, "  "))).Key);
        Assert.Equal("Label.Error.Exists", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.AddAsync(LabelCategories.Phone, "home OFFICE"))).Key);
        Assert.Equal("Label.Error.Exists", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.AddAsync(LabelCategories.Phone, "Fax"))).Key);
        Assert.Equal("Label.Error.Exists", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.AddAsync(LabelCategories.Phone, "Mobil"))).Key);   // the German word of a built-in counts too
        Assert.Equal("Label.Error.TooLong", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.AddAsync(LabelCategories.Phone, new string('x', 41)))).Key);
        Assert.Equal("Label.Error.Category", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.AddAsync("fax", "x"))).Key);
        await svc.AddAsync(LabelCategories.Email, "Home office");   // unique per category, not across them
    }

    [Fact]
    public async Task Rename_keeps_the_key_and_stays_unique()
    {
        using var env = new TestEnv();
        var svc = Service(env);
        var custom = await svc.AddAsync(LabelCategories.Address, "Warehouse");
        var renamed = await svc.RenameAsync(LabelCategories.Address, custom.Key, "Depot");
        Assert.Equal(custom.Key, renamed.Key);
        Assert.Equal("Depot", renamed.Label);
        await svc.RenameAsync(LabelCategories.Address, custom.Key, "depot");   // only the spelling: allowed for the same label
        Assert.Equal("Label.Error.Exists", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.RenameAsync(LabelCategories.Address, custom.Key, "Invoice"))).Key);
        Assert.Equal("Label.Error.Empty", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.RenameAsync(LabelCategories.Address, custom.Key, ""))).Key);
        Assert.Equal("Label.Error.NotFound", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.RenameAsync(LabelCategories.Address, "custom-999", "x"))).Key);
    }

    [Fact]
    public async Task Move_reorders_within_a_category()
    {
        using var env = new TestEnv();
        var svc = Service(env);
        await svc.MoveAsync(LabelCategories.Phone, "central", 1);
        Assert.Equal(["central", "business", "mobile", "fax", "private"], (await svc.ListAsync(LabelCategories.Phone)).Select(l => l.Key));
        await svc.MoveAsync(LabelCategories.Phone, "central", 99);   // out of range = the end
        Assert.Equal(["business", "mobile", "fax", "private", "central"], (await svc.ListAsync(LabelCategories.Phone)).Select(l => l.Key));
        Assert.Equal(["business", "private"], (await svc.ListAsync(LabelCategories.Email)).Select(l => l.Key));   // other categories untouched
    }

    [Fact]
    public async Task Hide_removes_a_label_from_the_pickers_but_not_from_the_data()
    {
        using var env = new TestEnv();
        var svc = Service(env);
        var id = await env.Contacts.CreateAsync(new Contact { LastName = "N", Phones = { new Phone { Kind = "fax", Number = "0711 1" } } });
        await svc.SetHiddenAsync(LabelCategories.Phone, "fax", true);
        var catalog = await svc.LoadCatalogAsync();
        Assert.DoesNotContain(catalog.Visible(LabelCategories.Phone), l => l.Key == "fax");
        Assert.Contains((await svc.ListAsync(LabelCategories.Phone)), l => l.Key == "fax" && l.Hidden);
        using var _ = Loc.Scope("en");
        Assert.Equal("Fax", (await env.Contacts.GetAsync(id))!.Phones[0].DisplayKind);   // the contact still shows its label
        await svc.SetHiddenAsync(LabelCategories.Phone, "fax", false);
        Assert.Contains((await svc.LoadCatalogAsync()).Visible(LabelCategories.Phone), l => l.Key == "fax");
    }

    [Fact]
    public async Task The_default_label_cannot_be_hidden_so_a_picker_is_never_empty()
    {
        using var env = new TestEnv();
        var svc = Service(env);
        Assert.Equal("Label.Error.HideDefault", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.SetHiddenAsync(LabelCategories.Email, "business", true))).Key);
        await svc.SetDefaultAsync(LabelCategories.Email, "private");
        await svc.SetHiddenAsync(LabelCategories.Email, "business", true);
        Assert.Equal("Label.Error.HideDefault", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.SetHiddenAsync(LabelCategories.Email, "private", true))).Key);
        Assert.Equal(["private"], (await svc.LoadCatalogAsync()).Visible(LabelCategories.Email).Select(l => l.Key));
    }

    [Fact]
    public async Task Default_is_one_per_category_and_must_be_visible()
    {
        using var env = new TestEnv();
        var svc = Service(env);
        await svc.SetDefaultAsync(LabelCategories.Email, "private");
        Assert.Equal("private", await svc.DefaultKeyAsync(LabelCategories.Email));
        Assert.Single(await svc.ListAsync(LabelCategories.Email), l => l.IsDefault);
        Assert.Equal("business", await svc.DefaultKeyAsync(LabelCategories.Phone));   // other categories untouched

        var custom = await svc.AddAsync(LabelCategories.Phone, "Home office");
        await svc.SetDefaultAsync(LabelCategories.Phone, custom.Key);
        Assert.Equal(custom.Key, await svc.DefaultKeyAsync(LabelCategories.Phone));

        await svc.SetDefaultAsync(LabelCategories.Phone, "mobile");
        await svc.SetHiddenAsync(LabelCategories.Phone, "fax", true);
        Assert.Equal("Label.Error.DefaultHidden", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.SetDefaultAsync(LabelCategories.Phone, "fax"))).Key);
        Assert.Equal("Label.Error.NotFound", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.SetDefaultAsync(LabelCategories.Phone, "nope"))).Key);
    }

    [Fact]
    public async Task Delete_only_unused_user_labels()
    {
        using var env = new TestEnv();
        var svc = Service(env);
        Assert.Equal("Label.Error.BuiltinDelete", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.DeleteAsync(LabelCategories.Phone, "fax"))).Key);

        var unused = await svc.AddAsync(LabelCategories.Phone, "Unused");
        var used = await svc.AddAsync(LabelCategories.Phone, "Used");
        var holder = await env.Contacts.CreateAsync(new Contact { LastName = "N", Phones = { new Phone { Kind = used.Key, Number = "0711 1" } } });
        await env.Contacts.DeleteAsync(holder);   // a contact in the recycle bin still uses its label

        var usage = await svc.ListWithUsageAsync(LabelCategories.Phone);
        Assert.Equal(1, usage.Single(u => u.Label.Key == used.Key).UseCount);
        Assert.False(usage.Single(u => u.Label.Key == used.Key).CanDelete);
        Assert.True(usage.Single(u => u.Label.Key == unused.Key).CanDelete);

        var inUse = await Assert.ThrowsAsync<RegardValidationException>(() => svc.DeleteAsync(LabelCategories.Phone, used.Key));
        Assert.Equal("Label.Error.InUse", inUse.Key);
        await svc.DeleteAsync(LabelCategories.Phone, unused.Key);
        Assert.DoesNotContain(await svc.ListAsync(LabelCategories.Phone), l => l.Key == unused.Key);

        await env.Contacts.PurgeAsync(holder);   // purged: nothing uses it any more
        await svc.DeleteAsync(LabelCategories.Phone, used.Key);
        Assert.DoesNotContain(await svc.ListAsync(LabelCategories.Phone), l => l.Key == used.Key);
    }

    [Fact]
    public async Task A_default_user_label_cannot_be_deleted()
    {
        using var env = new TestEnv();
        var svc = Service(env);
        var custom = await svc.AddAsync(LabelCategories.Email, "Newsletter");
        await svc.SetDefaultAsync(LabelCategories.Email, custom.Key);
        Assert.Equal("Label.Error.DeleteDefault", (await Assert.ThrowsAsync<RegardValidationException>(() => svc.DeleteAsync(LabelCategories.Email, custom.Key))).Key);
    }

    [Fact]
    public async Task Resolve_accepts_key_stored_label_display_label_and_the_words_of_both_languages()
    {
        using var env = new TestEnv();
        var svc = Service(env);
        var custom = await svc.AddAsync(LabelCategories.Phone, "Home office");
        Assert.Equal("mobile", await svc.ResolveAsync(LabelCategories.Phone, "mobile"));
        Assert.Equal("mobile", await svc.ResolveAsync(LabelCategories.Phone, "MOBIL"));
        Assert.Equal("central", await svc.ResolveAsync(LabelCategories.Phone, "main line"));
        Assert.Equal("central", await svc.ResolveAsync(LabelCategories.Phone, "Zentrale"));
        Assert.Equal(custom.Key, await svc.ResolveAsync(LabelCategories.Phone, "home office"));
        Assert.Equal(custom.Key, await svc.ResolveAsync(LabelCategories.Phone, custom.Key));
        Assert.Null(await svc.ResolveAsync(LabelCategories.Phone, "nothing"));
        Assert.Null(await svc.ResolveAsync(LabelCategories.Phone, " "));
        await svc.RenameAsync(LabelCategories.Phone, "mobile", "Cell");
        Assert.Equal("mobile", await svc.ResolveAsync(LabelCategories.Phone, "cell"));
        Assert.Equal("mobile", await svc.ResolveAsync(LabelCategories.Phone, "mobile"));   // the key still works
    }

    [Fact]
    public async Task GetOrCreate_returns_an_existing_label_or_adds_one()
    {
        using var env = new TestEnv();
        var svc = Service(env);
        Assert.Equal("fax", (await svc.GetOrCreateAsync(LabelCategories.Phone, "fax")).Key);
        var created = await svc.GetOrCreateAsync(LabelCategories.Phone, "Holiday home");
        Assert.Equal(created.Key, (await svc.GetOrCreateAsync(LabelCategories.Phone, "holiday home")).Key);
        Assert.Equal(6, (await svc.ListAsync(LabelCategories.Phone)).Count);
    }

    [Fact]
    public async Task Contacts_show_the_label_text_and_unknown_keys_as_they_are()
    {
        using var env = new TestEnv();
        var svc = Service(env);
        var custom = await svc.AddAsync(LabelCategories.Email, "Newsletter");
        var id = await env.Contacts.CreateAsync(new Contact
        {
            LastName = "N",
            Emails = { new Email { Kind = custom.Key, Address = "a@example.org" }, new Email { Kind = "private", Address = "b@example.org" }, new Email { Kind = "legacy-kind", Address = "c@example.org" } },
        });
        using var _ = Loc.Scope("de");
        var c = (await env.Contacts.GetAsync(id))!;
        Assert.Equal(["Newsletter", "Privat", "legacy-kind"], c.Emails.Select(e => e.DisplayKind));
        Assert.Equal(custom.Key, c.Emails[0].Kind);   // the stored value is the key
    }

    [Fact]
    public async Task The_contact_list_and_the_export_use_the_label_names()
    {
        using var env = new TestEnv();
        var svc = Service(env);
        await svc.RenameAsync(LabelCategories.Phone, "mobile", "Cell");
        await env.Contacts.CreateAsync(new Contact
        {
            LastName = "N", Phones = { new Phone { Kind = "mobile", Number = "0171 1" } }, Emails = { new Email { Kind = "private", Address = "a@example.org" } },
        });
        using var _ = Loc.Scope("de");
        var row = Assert.Single(await env.Search.SearchAsync(new ContactQuery()));
        Assert.Equal("Cell", row.MainPhoneLabel);
        Assert.Equal("Privat", row.MainEmailLabel);
        Assert.Equal("mobile", row.MainPhoneKind);

        var path = Path.Combine(env.Dir, "labels.xlsx");
        await new Services.ContactExportService(env.Db).ExportAsync(new ContactQuery(), [ExportColumn.Phone, ExportColumn.PhoneLabel, ExportColumn.Email, ExportColumn.EmailLabel], path);
        using var wb = new ClosedXML.Excel.XLWorkbook(path);
        var ws = wb.Worksheet(1);
        Assert.Equal("Telefon-Label", ws.Cell(1, 2).GetString());
        Assert.Equal("Cell", ws.Cell(2, 2).GetString());
        Assert.Equal("Privat", ws.Cell(2, 4).GetString());
    }

    [Fact]
    public async Task Demo_data_uses_labels_that_exist_in_the_label_table()
    {
        using var env = new TestEnv();
        var demoDir = env.Dir + "-demo";
        try
        {
            await Demo.DemoDataGenerator.EnsureDemoDataAsync(demoDir, reset: false, env.Time);
            var demo = RegardDatabase.Open(demoDir);
            await CheckKindsAsync(demo);
        }
        finally { SqliteConnection.ClearAllPools(); try { Directory.Delete(demoDir, true); } catch (IOException) { } }
    }

    private static async Task CheckKindsAsync(RegardDatabase db)
    {
        var svc = new LabelService(db);
        foreach (var (category, table) in new[] { ("phone", "phone"), ("email", "email"), ("address", "address") })
        {
            var keys = (await svc.ListAsync(category)).Select(l => l.Key).ToHashSet();
            using var conn = await db.OpenConnectionAsync();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT DISTINCT kind FROM {table}";
            using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) Assert.Contains(r.GetString(0), keys);
        }
    }
}

/// <summary>Migration 9 on databases of older versions (golden fixtures) and the text values of the label table.</summary>
public class LabelMigrationTests
{
    [Fact]
    public async Task An_old_database_gets_the_label_table_and_keeps_its_kinds()
    {
        using var env = new TestEnv();
        using (var conn = await env.Db.OpenConnectionAsync())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DROP TABLE labels; PRAGMA user_version = 8;";
            await cmd.ExecuteNonQueryAsync();
        }
        var id = await env.Contacts.CreateAsync(new Contact { LastName = "N", Phones = { new Phone { Kind = "fax", Number = "0711 1" } } });
        var reopened = RegardDatabase.Open(env.Dir);   // migrates 8 -> 9
        var svc = new LabelService(reopened);
        Assert.Equal(5, (await svc.ListAsync(LabelCategories.Phone)).Count);
        Assert.Equal("business", await svc.DefaultKeyAsync(LabelCategories.Phone));
        Assert.Equal("fax", (await new ContactService(reopened).GetAsync(id))!.Phones[0].Kind);
        Assert.Equal(9, RegardDatabase.CurrentSchemaVersion);
    }
}
