using Microsoft.Data.Sqlite;

namespace Regard.Cli.Tests;

/// <summary>Data protection: purge, attach reveal/cleanup/unsafe open, Core validation shown by the CLI, demo guard, backup safety.</summary>
public class DataProtectionCliTests
{
    private static string At(int dayOffset, string time = "09:00") => CliSandbox.Today.AddDays(dayOffset).ToString("yyyy-MM-dd") + "T" + time;

    // ---------------------------------------------------------------- contact purge

    [Fact]
    [CliCommandTest("contact purge")]
    public void Purge_needs_the_recycle_bin_and_yes_and_removes_everything_of_the_contact()
    {
        using var s = new CliSandbox();
        var id = s.AddContact("--last-name", "Weg", "--tag", "NurHier").ToString();
        var other = s.AddContact("--last-name", "Bleibt").ToString();
        s.Ok("note", "add", id, "--text", "Notiz");
        var sole = s.Json("activity", "add", "--subject", "nur Weg", "--start", At(1), "--contact", id).GetProperty("id").GetInt64().ToString();
        var shared = s.Json("activity", "add", "--subject", "geteilt", "--start", At(1), "--contact", id + "," + other).GetProperty("id").GetInt64().ToString();
        var attId = s.Json("attach", "add", "--activity", sole, "--file", s.NewFile("a.txt")).GetProperty("id").GetInt64().ToString();
        var storedPath = s.Json("attach", "list", "--activity", sole)[0].GetProperty("path").GetString()!;

        // not in the bin: refused (exit 1) and nothing changes
        var live = s.Run("contact", "purge", id, "--yes");
        Assert.Equal(1, live.Code);
        Assert.Contains("Papierkorb", live.Err);
        s.Ok("contact", "delete", id, "--yes");

        Assert.Equal(3, s.Run("contact", "purge", id).Code); // needs --yes
        Assert.Equal(1, s.Json("contact", "deleted").GetArrayLength());

        var done = s.Json("contact", "purge", id, "--yes");
        Assert.True(done.GetProperty("purged").GetBoolean());
        Assert.Equal(0, s.Json("contact", "deleted").GetArrayLength());
        Assert.Equal(1, s.Run("contact", "show", id).Code);
        Assert.Equal(1, s.Run("activity", "show", sole).Code);
        Assert.False(File.Exists(storedPath));
        Assert.Equal(1, s.Run("attach", "open", attId).Code);
        Assert.Equal(other, s.Json("activity", "show", shared).GetProperty("activity").GetProperty("contactIds")[0].GetInt64().ToString());
        Assert.Equal(1, s.Json("contact", "list").GetArrayLength());
        Assert.Equal(0, s.Json("tag", "list").GetArrayLength()); // the tag only the purged contact had
        Assert.Equal(1, s.Run("contact", "purge", id, "--yes").Code); // gone
    }

    [Fact]
    [CliCommandTest("contact purge")]
    public void Purge_all_empties_the_recycle_bin_and_keeps_live_contacts()
    {
        using var s = new CliSandbox();
        var live = s.AddContact("--last-name", "Live");
        var d1 = s.AddContact("--last-name", "Eins").ToString();
        var d2 = s.AddContact("--last-name", "Zwei").ToString();
        s.Ok("contact", "delete", d1, "--yes");
        s.Ok("contact", "delete", d2, "--yes");

        Assert.Equal(3, s.Run("contact", "purge", "--all").Code);
        Assert.Equal(2, s.Json("contact", "deleted").GetArrayLength());
        Assert.Equal(2, s.Json("contact", "purge", "--all", "--yes").GetProperty("purged").GetInt32());
        Assert.Equal(0, s.Json("contact", "deleted").GetArrayLength());
        Assert.Equal(live, s.Json("contact", "list")[0].GetProperty("id").GetInt64());
        Assert.Contains("leer", s.Ok("contact", "purge", "--all", "--yes").Out);
    }

    [Fact]
    [CliCommandTest("activity list")]
    [CliCommandTest("tasks")]
    [CliCommandTest("calendar")]
    public void Lists_hide_activities_whose_contacts_are_all_deleted()
    {
        using var s = new CliSandbox();
        var a = s.AddContact("--last-name", "A").ToString();
        var b = s.AddContact("--last-name", "B").ToString();
        s.Ok("activity", "add", "--subject", "nur A", "--start", At(1), "--contact", a);
        s.Ok("activity", "add", "--subject", "A und B", "--start", At(1), "--contact", a + "," + b);
        s.Ok("activity", "add", "--subject", "ohne", "--start", At(1));
        Assert.Equal(3, s.Json("activity", "list").GetArrayLength());

        s.Ok("contact", "delete", a, "--yes");
        Assert.Equal(2, s.Json("activity", "list").GetArrayLength());
        Assert.Equal(2, s.Json("tasks", "--bucket", "open").GetArrayLength());
        Assert.Equal(2, s.Json("calendar", "--from", At(0, "00:00"), "--to", CliSandbox.Today.AddDays(3).ToString("yyyy-MM-dd")).GetArrayLength());

        s.Ok("contact", "restore", a);
        Assert.Equal(3, s.Json("activity", "list").GetArrayLength());
    }

    // ---------------------------------------------------------------- attachments

    private static (string Cid, string Aid, string AttId) WithAttachment(CliSandbox s, string fileName)
    {
        var cid = s.AddContact("--last-name", "Dateien").ToString();
        var aid = s.Json("activity", "add", "--subject", "T", "--start", At(1), "--contact", cid).GetProperty("id").GetInt64().ToString();
        var path = Path.Combine(s.Dir, fileName);
        Directory.CreateDirectory(s.Dir);
        File.WriteAllText(path, "content");
        var att = s.Json("attach", "add", "--activity", aid, "--file", path).GetProperty("id").GetInt64().ToString();
        return (cid, aid, att);
    }

    [Fact]
    [CliCommandTest("attach open")]
    public void Open_refuses_programs_and_scripts_without_yes()
    {
        using var s = new CliSandbox();
        var (_, _, att) = WithAttachment(s, "setup.exe");

        var refused = s.Run("attach", "open", att);
        Assert.Equal(3, refused.Code);
        Assert.Contains("--yes", refused.Err);
        Assert.Empty(s.OpenedFiles);

        Assert.Equal(att, s.Json("attach", "open", att, "--path-only").GetProperty("id").GetInt64().ToString()); // no launch, no refusal
        Assert.Empty(s.OpenedFiles);

        var ok = s.Json("attach", "open", att, "--yes");
        Assert.True(ok.GetProperty("opened").GetBoolean());
        Assert.Single(s.OpenedFiles);
    }

    [Theory]
    [InlineData("run.bat")]
    [InlineData("tool.ps1")]
    [InlineData("link.lnk")]
    [InlineData("INSTALL.MSI")]
    [CliCommandTest("attach open")]
    public void Open_refusal_covers_the_whole_unsafe_list(string name)
    {
        using var s = new CliSandbox();
        var (_, _, att) = WithAttachment(s, name);
        Assert.Equal(3, s.Run("attach", "open", att).Code);
        Assert.Empty(s.OpenedFiles);
    }

    [Fact]
    [CliCommandTest("attach open")]
    public void Open_of_a_normal_file_needs_no_confirmation()
    {
        using var s = new CliSandbox();
        var (_, _, att) = WithAttachment(s, "angebot.pdf");
        s.Ok("attach", "open", att);
        Assert.Single(s.OpenedFiles);
    }

    [Fact]
    [CliCommandTest("attach reveal")]
    public void Reveal_shows_the_stored_file_in_explorer_without_opening_it()
    {
        using var s = new CliSandbox();
        var (_, _, att) = WithAttachment(s, "setup.exe"); // revealing is safe even for programs

        var r = s.Json("attach", "reveal", att);
        Assert.True(r.GetProperty("revealed").GetBoolean());
        var shown = Assert.Single(s.RevealedFiles);
        Assert.Equal(r.GetProperty("path").GetString(), shown);
        Assert.True(File.Exists(shown));
        Assert.Empty(s.OpenedFiles);

        var pathOnly = s.Ok("attach", "reveal", att, "--path-only").Out.Trim();
        Assert.Equal(shown, pathOnly);
        Assert.Single(s.RevealedFiles);

        File.Delete(shown);
        Assert.Equal(1, s.Run("attach", "reveal", att).Code); // stored file missing
        Assert.Equal(1, s.Run("attach", "reveal", "999").Code);
        Assert.Equal(2, s.Run("attach", "reveal").Code);
    }

    [Fact]
    [CliCommandTest("attach cleanup")]
    public void Cleanup_reports_without_yes_and_deletes_orphans_with_yes()
    {
        using var s = new CliSandbox();
        var (_, _, att) = WithAttachment(s, "keep.txt");
        var kept = s.Json("attach", "list", "--activity", "1")[0].GetProperty("path").GetString()!;
        var attachments = Path.GetDirectoryName(kept)!;
        var orphan = Path.Combine(attachments, "aaaaaaaa00000001.bin");
        File.WriteAllText(orphan, "dead");
        File.SetLastWriteTimeUtc(orphan, DateTime.UtcNow.AddDays(-2));
        var young = Path.Combine(attachments, "bbbbbbbb00000002.bin");
        File.WriteAllText(young, "just copied");

        var dry = s.Json("attach", "cleanup");
        Assert.True(dry.GetProperty("dryRun").GetBoolean());
        Assert.Equal("aaaaaaaa00000001.bin", dry.GetProperty("orphanFiles")[0].GetString());
        Assert.True(File.Exists(orphan));
        Assert.Contains("--yes", s.Ok("attach", "cleanup").Out);

        var done = s.Json("attach", "cleanup", "--yes");
        Assert.Equal(1, done.GetProperty("removed").GetInt32());
        Assert.False(File.Exists(orphan));
        Assert.True(File.Exists(kept));
        Assert.True(File.Exists(young)); // too young to be sure it is an orphan

        File.Delete(kept);
        var missing = s.Json("attach", "cleanup");
        Assert.Equal(att, missing.GetProperty("missingFiles")[0].GetProperty("id").GetInt64().ToString());
        Assert.Contains("fehlt", s.Ok("attach", "cleanup").Out);
        Assert.Equal(1, s.Json("attach", "list", "--activity", "1").GetArrayLength()); // the row stays
    }

    // ---------------------------------------------------------------- validation lives in Core, the CLI shows the message

    [Fact]
    [CliCommandTest("activity add")]
    [CliCommandTest("activity edit")]
    public void Core_messages_reach_the_user_with_the_right_exit_code()
    {
        using var s = new CliSandbox();
        var end = s.Run("activity", "add", "--subject", "X", "--start", At(2), "--end", At(1));
        Assert.Equal(2, end.Code);
        Assert.Contains("Ende darf nicht vor dem Beginn", end.Err);

        var contact = s.Run("activity", "add", "--subject", "X", "--contact", "999");
        Assert.Equal(1, contact.Code); // a reference to something that does not exist
        Assert.Contains("999", contact.Err);

        var id = s.Json("activity", "add", "--subject", "Ok", "--start", At(1)).GetProperty("id").GetInt64().ToString();
        var blank = s.Run("activity", "edit", id, "--subject", "  ");
        Assert.Equal(2, blank.Code);
        Assert.Contains("Betreff", blank.Err);
        Assert.Equal("Ok", s.Json("activity", "show", id).GetProperty("activity").GetProperty("subject").GetString());

        var json = s.Run("activity", "edit", id, "--subject", "", "--json");
        Assert.Equal(2, json.Code);
        Assert.Contains("Betreff", json.Json().GetProperty("error").GetString());

        var deleted = s.AddContact("--last-name", "Weg").ToString();
        s.Ok("contact", "delete", deleted, "--yes");
        Assert.Equal(1, s.Run("activity", "edit", id, "--contact", deleted).Code); // not into the recycle bin
    }

    [Fact]
    [CliCommandTest("contact add")]
    [CliCommandTest("contact edit")]
    public void Contact_rules_come_from_the_service()
    {
        using var s = new CliSandbox();
        var noName = s.Run("contact", "add", "--status", "CUS");   // a status alone is no content
        Assert.Equal(2, noName.Code);
        Assert.Contains("mindestens ein Feld", noName.Err);

        var bad = s.Run("contact", "add", "--last-name", "X", "--status", "NOPE");
        Assert.Equal(2, bad.Code);
        Assert.Contains("NOPE", bad.Err);

        var id = s.AddContact("--last-name", "Ok", "--status", "CUS").ToString();
        Assert.Equal(2, s.Run("contact", "edit", id, "--status", "ZZZ").Code);
        Assert.Equal(2, s.Run("contact", "edit", id, "--last-name", "").Code); // nothing left to identify the contact
        Assert.Equal("CUS", s.Json("contact", "show", id).GetProperty("statusCode").GetString());
        s.Ok("contact", "edit", id, "--status", "par"); // spelling is normalized
        Assert.Equal("PAR", s.Json("contact", "show", id).GetProperty("statusCode").GetString());
    }

    [Fact]
    [CliCommandTest("activity add")]
    [CliCommandTest("activity show")]
    public void All_day_items_use_the_exclusive_end_rule()
    {
        using var s = new CliSandbox();
        var day = CliSandbox.Today.AddDays(3).ToString("yyyy-MM-dd");
        var id = s.Json("activity", "add", "--subject", "Messe", "--start", day, "--all-day").GetProperty("id").GetInt64().ToString();
        var a = s.Json("activity", "show", id).GetProperty("activity");
        var start = DateTimeOffset.Parse(a.GetProperty("start").GetString()!);
        var end = DateTimeOffset.Parse(a.GetProperty("end").GetString()!);
        Assert.Equal(CliSandbox.Today.AddDays(3), start.DateTime);
        Assert.Equal(CliSandbox.Today.AddDays(4), end.DateTime); // 00:00 of the next day, not 23:59

        var multi = s.Json("activity", "add", "--subject", "Urlaub", "--start", day, "--end", CliSandbox.Today.AddDays(5).ToString("yyyy-MM-dd"), "--all-day")
            .GetProperty("id").GetInt64().ToString();
        var m = s.Json("activity", "show", multi).GetProperty("activity");
        Assert.Equal(CliSandbox.Today.AddDays(6), DateTimeOffset.Parse(m.GetProperty("end").GetString()!).DateTime);
        Assert.Contains("ganztägig", s.Ok("activity", "show", id).Out);
    }

    // ---------------------------------------------------------------- backup and demo safety

    [Fact]
    [CliCommandTest("backup create")]
    public void Backup_into_the_data_folder_is_refused_and_a_failed_restore_changes_nothing()
    {
        using var s = new CliSandbox();
        s.AddContact("--company", "Bleibt GmbH");

        var inside = s.Run("backup", "create", "--out", Path.Combine(s.Dir, "sicherung.zip"));
        Assert.Equal(2, inside.Code);
        Assert.Contains("Datenordner", inside.Err);
        Assert.False(File.Exists(Path.Combine(s.Dir, "sicherung.zip")));

        var zip = s.OutFile("ok.zip");
        s.Ok("backup", "create", "--out", zip);
        Assert.False(File.Exists(zip + ".tmp"));
    }

    [Fact]
    [CliCommandTest("backup restore")]
    public void Restore_of_a_damaged_zip_is_refused_with_exit_1_and_keeps_the_data()
    {
        using var s = new CliSandbox();
        s.AddContact("--company", "Bleibt GmbH");
        var bad = s.OutFile("kaputt.zip");
        File.WriteAllText(bad, "kein zip");

        var r = s.Run("backup", "restore", "--from", bad, "--overwrite", "--yes");
        Assert.Equal(1, r.Code);
        Assert.Equal("Bleibt GmbH", s.Json("contact", "list")[0].GetProperty("company").GetString());
        SqliteConnection.ClearAllPools();
        var parent = Path.GetDirectoryName(s.Dir)!;
        Assert.Empty(Directory.GetDirectories(parent, Path.GetFileName(s.Dir) + ".restore-*"));      // no staging folder left
        Assert.Empty(Directory.GetDirectories(parent, Path.GetFileName(s.Dir) + ".pre-restore-*"));  // nothing moved aside
    }

    [Fact]
    [CliCommandTest("demo reset")]
    public void Demo_mode_refuses_a_folder_with_contacts_that_is_not_a_demo_folder()
    {
        using var s = new CliSandbox();
        s.AddContact("--company", "Echte Firma GmbH");

        var start = s.Run("--demo", "contact", "list");
        Assert.Equal(1, start.Code);
        Assert.Contains("nicht als Demo", start.Err);
        var reset = s.Run("--demo", "demo", "reset", "--yes");
        Assert.Equal(1, reset.Code);

        Assert.Equal(1, s.Json("contact", "list").GetArrayLength()); // untouched
        Assert.Equal("Echte Firma GmbH", s.Json("contact", "list")[0].GetProperty("company").GetString());
    }

    [Fact]
    [CliCommandTest("demo reset")]
    public void Demo_reset_needs_flag_and_marker()
    {
        using var s = new CliSandbox();
        Assert.Equal(0, s.Run("--demo", "stats").Code); // generates and flags
        Assert.Equal(0, s.Run("--demo", "demo", "reset", "--yes").Code);

        File.Delete(Path.Combine(s.Dir, "demo.marker"));
        var r = s.Run("--demo", "demo", "reset", "--yes");
        Assert.Equal(1, r.Code);
        Assert.Contains("demo.marker", r.Err);
        Assert.True(s.Json("--demo", "stats").GetProperty("contacts").GetInt32() > 100);
    }

    [Fact]
    [CliCommandTest("status add")]
    [CliCommandTest("status edit")]
    public void Status_rules_come_from_the_service()
    {
        using var s = new CliSandbox();
        var color = s.Run("status", "add", "--code", "TST", "--label", "Test", "--color", "rot");
        Assert.Equal(2, color.Code);
        Assert.Contains("#RRGGBB", color.Err);
        Assert.Equal(2, s.Run("status", "add", "--code", "T S T", "--label", "Test").Code);
        s.Ok("status", "add", "--code", "tst", "--label", "Test", "--color", "#00838f");
        Assert.Equal(2, s.Run("status", "edit", "TST", "--color", "grün").Code);
        Assert.Equal("#00838F", s.Json("status", "list").EnumerateArray().First(x => x.GetProperty("code").GetString() == "TST").GetProperty("color").GetString());
    }
}
