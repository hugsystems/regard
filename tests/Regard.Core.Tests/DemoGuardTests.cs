namespace Regard.Core.Tests;

public class DemoGuardTests
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // these tests check the German texts

    private static DataLocation Demo(string dir) => DataLocation.FromDirectory(dir, demo: true);

    [Fact]
    public void Real_default_folder_is_LocalAppData_Regard()
    {
        Assert.Equal(Path.Combine(@"C:\Users\x\AppData\Local", "Regard"), DemoGuard.RealDefaultDir(@"C:\Users\x\AppData\Local"));
    }

    [Fact]
    public async Task Demo_in_the_real_default_folder_is_refused()
    {
        using var t = new TempFolder();
        var localAppData = t.Sub("local");
        var real = Path.Combine(localAppData, "Regard");

        var ex = await Assert.ThrowsAsync<DemoGuardException>(() => DemoGuard.EnsureAsync(Demo(real), reset: false, localAppData: localAppData));
        Assert.Contains("echten Datenordner", ex.Message);
        await Assert.ThrowsAsync<DemoGuardException>(() => DemoGuard.EnsureAsync(Demo(real + "\\"), reset: true, localAppData: localAppData));
        Assert.False(Directory.Exists(real));
    }

    [Fact]
    public async Task Folder_with_contacts_but_without_demo_flag_does_not_start_in_demo_mode()
    {
        using var t = new TempFolder();
        var dir = t.Sub("real-data");
        var db = RegardDatabase.Open(dir);
        var contacts = new ContactService(db);
        var id = await contacts.CreateAsync(new Contact { LastName = "Echt" });
        await File.WriteAllTextAsync(Path.Combine(dir, "demo.marker"), "marker alone must not be enough");

        var ex = await Assert.ThrowsAsync<DemoGuardException>(() => DemoGuard.EnsureAsync(Demo(dir), reset: false, localAppData: t.Sub("local")));
        Assert.Contains("nicht als Demo", ex.Message);
        await Assert.ThrowsAsync<DemoGuardException>(() => DemoGuard.EnsureAsync(Demo(dir), reset: true, localAppData: t.Sub("local")));

        Assert.Equal("Echt", (await contacts.GetAsync(id))!.LastName);
        Assert.Single(await new ContactSearch(db).SearchAsync(new ContactQuery()));
    }

    [Fact]
    public async Task Generates_into_a_new_folder_sets_the_database_flag_and_resets_only_with_flag_and_marker()
    {
        using var t = new TempFolder();
        var dir = t.Sub("demo");
        var local = t.Sub("local");

        var first = await DemoGuard.EnsureAsync(Demo(dir), reset: false, localAppData: local);
        Assert.True(first.Generated);
        Assert.True(await DemoGuard.IsFlaggedAsync(dir));
        Assert.True(File.Exists(Path.Combine(dir, "demo.marker")));

        var db = RegardDatabase.Open(dir);
        Assert.Equal("1", await MetaStore.GetAsync(db, DemoGuard.MetaKey));
        var contacts = new ContactService(db);
        var all = await new ContactSearch(db).SearchAsync(new ContactQuery());
        await contacts.DeleteAsync(all[0].Id);

        // second start: nothing is regenerated
        var again = await DemoGuard.EnsureAsync(Demo(dir), reset: false, localAppData: local);
        Assert.False(again.Generated);
        Assert.Equal(all.Count, again.Contacts); // the summary counts the deleted contact too: nothing was regenerated

        // reset with flag and marker works
        var reset = await DemoGuard.EnsureAsync(Demo(dir), reset: true, localAppData: local);
        Assert.True(reset.Generated);
        Assert.Equal(all.Count, reset.Contacts);
        Assert.True(await DemoGuard.IsFlaggedAsync(dir));

        // flag present but marker missing: reset refused
        File.Delete(Path.Combine(dir, "demo.marker"));
        var ex = await Assert.ThrowsAsync<DemoGuardException>(() => DemoGuard.EnsureAsync(Demo(dir), reset: true, localAppData: local));
        Assert.Contains("demo.marker", ex.Message);
        Assert.Equal(all.Count, (await new ContactSearch(RegardDatabase.Open(dir)).SearchAsync(new ContactQuery())).Count);
    }

    [Fact]
    public async Task An_empty_existing_database_without_flag_may_be_filled_with_demo_data()
    {
        using var t = new TempFolder();
        var dir = t.Sub("empty");
        RegardDatabase.Open(dir);

        var r = await DemoGuard.EnsureAsync(Demo(dir), reset: false, localAppData: t.Sub("local"));
        Assert.True(r.Generated);
        Assert.True(await DemoGuard.IsFlaggedAsync(dir));
    }

    [Fact]
    public async Task Database_demo_flag_is_stored_in_the_meta_table_and_survives_reopen()
    {
        using var env = new TestEnv();
        Assert.Null(await MetaStore.GetAsync(env.Db, "demo"));
        await MetaStore.SetAsync(env.Db, "demo", "1");
        await MetaStore.SetAsync(env.Db, "demo", "1");
        Assert.Equal("1", await MetaStore.GetAsync(RegardDatabase.Open(env.Dir), "demo"));
    }
}
