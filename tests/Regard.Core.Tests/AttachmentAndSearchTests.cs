namespace Regard.Core.Tests;

public class AttachmentAndSearchTests
{
    [Theory]
    [InlineData("setup.exe", true)]
    [InlineData("SETUP.EXE", true)]
    [InlineData("run.bat", true)]
    [InlineData("run.cmd", true)]
    [InlineData("x.com", true)]
    [InlineData("x.scr", true)]
    [InlineData("x.msi", true)]
    [InlineData("x.ps1", true)]
    [InlineData("x.vbs", true)]
    [InlineData("x.js", true)]
    [InlineData("x.jse", true)]
    [InlineData("x.wsf", true)]
    [InlineData("link.lnk", true)]
    [InlineData("site.url", true)]
    [InlineData("x.hta", true)]
    [InlineData("x.reg", true)]
    [InlineData("x.jar", true)]
    [InlineData("x.cpl", true)]
    [InlineData("x.pif", true)]
    [InlineData("Rechnung.pdf.exe", true)]
    [InlineData("setup.exe.", true)]
    [InlineData(@"C:\attachments\0123abcd.exe", true)]
    [InlineData("Rechnung.pdf", false)]
    [InlineData("Kalkulation.xlsx", false)]
    [InlineData("foto.jpg", false)]
    [InlineData("exe", false)]
    [InlineData("notes.exe.txt", false)]
    [InlineData("archiv.zip", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsPotentiallyUnsafe_flags_programs_scripts_and_shortcuts(string? name, bool expected)
    {
        Assert.Equal(expected, AttachmentService.IsPotentiallyUnsafe(name));
    }

    [Fact]
    public async Task Stored_attachments_keep_their_extension_so_the_check_works_on_the_stored_path()
    {
        using var env = new TestEnv();
        var c = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        var h = await env.History.AddAsync(new HistoryEntry { ContactId = c, Type = HistoryTypes.Note, OccurredAt = env.Time.GetLocalNow(), Subject = "x" });
        var a = await env.Attachments.AddAsync(OwnerTypes.History, h, env.WriteFile("Setup.EXE", "MZ"));
        Assert.True(AttachmentService.IsPotentiallyUnsafe(env.Attachments.GetFullPath(a)));
        Assert.True(AttachmentService.IsPotentiallyUnsafe(a.FileName));
    }

    private static async Task<(long History, Attachment Att)> OneAttachmentAsync(TestEnv env)
    {
        var c = await env.Contacts.CreateAsync(new Contact { LastName = "A" });
        var h = await env.History.AddAsync(new HistoryEntry { ContactId = c, Type = HistoryTypes.Note, OccurredAt = env.Time.GetLocalNow(), Subject = "x" });
        return (h, await env.Attachments.AddAsync(OwnerTypes.History, h, env.WriteFile("a.txt", "content")));
    }

    [Fact]
    public async Task Cleanup_removes_files_without_a_row_and_reports_rows_without_a_file()
    {
        using var env = new TestEnv();
        var (_, kept) = await OneAttachmentAsync(env);
        var (_, lost) = await OneAttachmentAsync(env);
        File.Delete(env.Attachments.GetFullPath(lost));
        var orphan = Path.Combine(env.Db.AttachmentsDir, "aaaaaaaa00000001.bin");
        File.WriteAllText(orphan, "dead");

        var report = await env.Attachments.CleanupOrphansAsync(minAge: TimeSpan.Zero);

        Assert.Equal(new[] { "aaaaaaaa00000001.bin" }, report.OrphanFiles);
        Assert.Equal(1, report.RemovedCount);
        Assert.False(File.Exists(orphan));
        Assert.True(File.Exists(env.Attachments.GetFullPath(kept)));
        Assert.Equal(lost.Id, Assert.Single(report.MissingFiles).Id);
        Assert.NotNull(await env.Attachments.GetAsync(lost.Id)); // the row is only reported, never removed
    }

    [Fact]
    public async Task Cleanup_dry_run_changes_nothing()
    {
        using var env = new TestEnv();
        var orphan = Path.Combine(env.Db.AttachmentsDir, "aaaaaaaa00000001.bin");
        File.WriteAllText(orphan, "dead");

        var report = await env.Attachments.CleanupOrphansAsync(dryRun: true, minAge: TimeSpan.Zero);

        Assert.Single(report.OrphanFiles);
        Assert.Equal(0, report.RemovedCount);
        Assert.True(File.Exists(orphan));
    }

    [Fact]
    public async Task Cleanup_skips_files_younger_than_the_minimum_age()
    {
        using var env = new TestEnv();
        var fresh = Path.Combine(env.Db.AttachmentsDir, "bbbbbbbb00000002.bin"); // e.g. copied just now, row not inserted yet
        File.WriteAllText(fresh, "being added");
        var old = Path.Combine(env.Db.AttachmentsDir, "cccccccc00000003.bin");
        File.WriteAllText(old, "old");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));

        var report = await env.Attachments.CleanupOrphansAsync(); // default: 24 hours

        Assert.Equal(new[] { "cccccccc00000003.bin" }, report.OrphanFiles);
        Assert.True(File.Exists(fresh));
        Assert.False(File.Exists(old));
    }

    [Fact]
    public async Task Cleanup_on_a_clean_folder_reports_nothing()
    {
        using var env = new TestEnv();
        await OneAttachmentAsync(env);
        var report = await env.Attachments.CleanupOrphansAsync(minAge: TimeSpan.Zero);
        Assert.Empty(report.OrphanFiles);
        Assert.Empty(report.MissingFiles);
    }

    // ---------------------------------------------------------------- prefix search with umlauts

    private static async Task<TestEnv> NamesAsync(params string[] lastNames)
    {
        var env = new TestEnv();
        foreach (var n in lastNames) await env.Contacts.CreateAsync(new Contact { LastName = n });
        return env;
    }

    private static async Task<string[]> Find(TestEnv env, ConditionOperator op, string value, ContactField field = ContactField.Name) =>
        (await env.Search.SearchAsync(new ContactQuery { Conditions = { new ContactCondition(field, op, value) } }))
        .Select(r => r.DisplayName).Order().ToArray();

    [Theory]
    [InlineData("Michae", "Michael")]
    [InlineData("Michael", "Michael")]
    [InlineData("Müll", "Müller")]
    [InlineData("Muell", "Müller")]
    [InlineData("Muel", "Müller")]
    [InlineData("Mül", "Müller")]
    [InlineData("Mue", "Müller")]
    [InlineData("Straus", "Strauß")]
    [InlineData("Strauss", "Strauß")]
    [InlineData("Boe", "Böhm")]
    [InlineData("Bö", "Böhm")]
    [InlineData("Kaes", "Käser")]
    public async Task Begins_with_matches_the_folded_and_the_expanded_variant(string typed, string expected)
    {
        using var env = await NamesAsync("Michael", "Müller", "Strauß", "Böhm", "Käser", "Schmidt");
        Assert.Equal(new[] { expected }, await Find(env, ConditionOperator.BeginsWith, typed));
    }

    [Theory]
    [InlineData("ell", "Müller")]   // only the expanded variant "mueller" contains "ell"
    [InlineData("ael", "Michael")]
    [InlineData("chae", "Michael")]
    [InlineData("ller", "Müller")]
    [InlineData("auss", "Strauß")]
    public async Task Contains_matches_the_folded_and_the_expanded_variant(string typed, string expected)
    {
        using var env = await NamesAsync("Michael", "Müller", "Strauß", "Schmidt");
        Assert.Equal(new[] { expected }, await Find(env, ConditionOperator.Contains, typed));
    }

    [Fact]
    public async Task Equals_matches_either_spelling_and_other_fields_use_the_same_rule()
    {
        using var env = await NamesAsync("Müller");
        Assert.Single(await Find(env, ConditionOperator.Equals, "Mueller"));
        Assert.Single(await Find(env, ConditionOperator.Equals, "Müller"));
        Assert.Single(await Find(env, ConditionOperator.Equals, "Muller"));

        var id = (await env.Search.SearchAsync(new ContactQuery())).Single().Id;
        var c = (await env.Contacts.GetAsync(id))!;
        c.Addresses.Add(new Address { City = "Überlingen" });
        await env.Contacts.UpdateAsync(c);
        Assert.Single(await Find(env, ConditionOperator.BeginsWith, "Ueb", ContactField.Ort));
        Assert.Single(await Find(env, ConditionOperator.BeginsWith, "Üb", ContactField.Ort));
        Assert.Single(await Find(env, ConditionOperator.Contains, "ueber", ContactField.Ort));
    }

    [Fact]
    public async Task Quick_search_finds_the_same_names_with_partial_umlaut_spellings()
    {
        using var env = await NamesAsync("Michael", "Müller");
        foreach (var typed in new[] { "Michae", "Müll", "Muel", "Mueller" })
            Assert.Single(await env.Search.SearchAsync(new ContactQuery { QuickText = typed }));
    }

    [Fact]
    public void FoldExpanded_expands_umlauts_without_collapsing_and_strips_other_diacritics()
    {
        Assert.Equal("mueller", TextFold.FoldExpanded("Müller"));
        Assert.Equal("strauss", TextFold.FoldExpanded("Strauß"));
        Assert.Equal("andre", TextFold.FoldExpanded("André"));
        Assert.Equal("", TextFold.FoldExpanded(null));
    }
}
