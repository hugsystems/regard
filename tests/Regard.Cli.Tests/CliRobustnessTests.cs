using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Regard.Cli.Tests;

/// <summary>Script safety: refusing a mistyped data folder, confirmation exit code, no silent overwrite, backup rotation, idempotent add/delete.</summary>
public class CliRobustnessTests
{
    private static CliResult RunRaw(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = CliEntry.Run(args, o, e, new CliEnvironment { GetEnv = name => name == "REGARD_LANG" ? "de" : null });
        SqliteConnection.ClearAllPools();
        return new CliResult(code, o.ToString(), e.ToString());
    }

    // ---- data folder ----

    [Fact]
    public void A_data_dir_without_database_is_refused_and_not_created_unless_create_is_given()
    {
        var dir = Path.Combine(Path.GetTempPath(), "regard-cli-typo-" + Guid.NewGuid().ToString("N"));
        try
        {
            var r = RunRaw("--data-dir", dir, "stats", "--json");
            Assert.Equal(1, r.Code);
            Assert.Contains("--create", r.Json().GetProperty("error").GetString());
            Assert.False(Directory.Exists(dir));

            var backup = RunRaw("--data-dir", dir, "backup", "create", "--out", dir + "-out.zip");
            Assert.Equal(1, backup.Code);
            Assert.False(File.Exists(dir + "-out.zip"));

            var created = RunRaw("--data-dir", dir, "--create", "stats", "--json");
            Assert.Equal(0, created.Code);
            Assert.Equal(0, created.Json().GetProperty("contacts").GetInt32());
            Assert.True(File.Exists(Path.Combine(dir, "regard.db")));

            Assert.Equal(0, RunRaw("--data-dir", dir, "stats").Code); // exists now: no flag needed
        }
        finally { SqliteConnection.ClearAllPools(); try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    [Fact]
    public void Restore_into_a_new_folder_still_works_without_create()
    {
        using var s = new CliSandbox();
        s.AddContact("--last-name", "Rest");
        var zip = s.OutFile("restore.zip");
        s.Ok("backup", "create", "--out", zip);
        var target = Path.Combine(Path.GetTempPath(), "regard-cli-restore-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Equal(0, RunRaw("--data-dir", target, "backup", "restore", "--from", zip).Code);
            Assert.Equal(1, RunRaw("--data-dir", target, "stats", "--json").Json().GetProperty("contacts").GetInt32());
        }
        finally { SqliteConnection.ClearAllPools(); try { Directory.Delete(target, true); } catch (IOException) { } }
    }

    // ---- exit code 3 ----

    [Fact]
    public void Destructive_commands_without_yes_exit_with_3_and_change_nothing()
    {
        using var s = new CliSandbox();
        var id = s.AddContact("--last-name", "Bleibt").ToString();
        var refused = s.Run("contact", "delete", id);
        Assert.Equal(3, refused.Code);
        Assert.Contains("--yes", refused.Err);
        Assert.Equal(1, s.Json("contact", "list").GetArrayLength());

        var json = s.Run("contact", "delete", id, "--json");
        Assert.Equal(3, json.Code);
        Assert.Equal(3, json.Json().GetProperty("exitCode").GetInt32());
        Assert.Equal(2, s.Run("contact", "show", "abc").Code); // a usage error stays 2
        Assert.Equal(1, s.Run("contact", "show", "9999").Code); // not found stays 1
    }

    // ---- export overwrite ----

    [Fact]
    public void Export_refuses_to_overwrite_without_yes()
    {
        using var s = new CliSandbox();
        s.AddContact("--last-name", "Export");
        var file = s.OutFile("liste.xlsx");
        s.Ok("export", "xlsx", "--out", file);
        File.WriteAllText(file, "vorhandene Datei");

        var refused = s.Run("export", "xlsx", "--out", file);
        Assert.Equal(3, refused.Code);
        Assert.Equal("vorhandene Datei", File.ReadAllText(file));

        s.Ok("export", "xlsx", "--out", file, "--yes");
        Assert.NotEqual("vorhandene Datei", File.ReadAllText(file, System.Text.Encoding.Latin1));
    }

    // ---- backup rotation ----

    private static readonly DateTimeOffset T0 = new(2026, 3, 2, 8, 5, 0, TimeSpan.FromHours(1));

    [Fact]
    [CliCommandTest("backup create")]
    public void Backup_into_a_folder_names_the_file_by_date_and_keep_removes_the_oldest()
    {
        using var s = new CliSandbox();
        var clock = new FixedTime(T0);
        s.Time = clock;
        s.AddContact("--last-name", "Sicherung");
        var folder = Path.Combine(s.OutDir, "nas");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "andere-datei.zip"), "bleibt"); // never touched by the rotation

        for (var day = 0; day < 4; day++)
        {
            clock.Now = T0.AddDays(day);
            var r = s.Json("backup", "create", "--out", folder + Path.DirectorySeparatorChar, "--keep", "2");
            Assert.Equal(Path.Combine(folder, $"regard-backup-{clock.Now:yyyy-MM-dd}_080500.zip"), r.GetProperty("path").GetString());
        }
        var names = Directory.GetFiles(folder).Select(Path.GetFileName).OrderBy(n => n).ToArray();
        Assert.Equal(new[] { "andere-datei.zip", "regard-backup-2026-03-04_080500.zip", "regard-backup-2026-03-05_080500.zip" }, names);
    }

    [Fact]
    public void Backup_out_may_contain_date_placeholders_and_keep_needs_the_standard_name()
    {
        using var s = new CliSandbox();
        s.Time = new FixedTime(T0);
        s.AddContact("--last-name", "Platzhalter");
        var pattern = Path.Combine(s.OutDir, "regard-backup-{datetime}.zip");
        var r = s.Json("backup", "create", "--out", pattern, "--keep", "5");
        Assert.Equal(Path.Combine(s.OutDir, "regard-backup-2026-03-02_0805.zip"), r.GetProperty("path").GetString());
        Assert.True(File.Exists(r.GetProperty("path").GetString()));

        var dated = s.Json("backup", "create", "--out", Path.Combine(s.OutDir, "mein-{date}.zip"));
        Assert.EndsWith("mein-2026-03-02.zip", dated.GetProperty("path").GetString());

        // --keep only knows how to rotate the standard names
        Assert.Equal(2, s.Run("backup", "create", "--out", Path.Combine(s.OutDir, "irgendwas.zip"), "--keep", "3").Code);
        Assert.Equal(2, s.Run("backup", "create", "--out", pattern, "--keep", "0", "--yes").Code);
        Assert.Equal(2, s.Run("backup", "create", "--out", pattern, "--keep", "viele", "--yes").Code);
    }

    [Fact]
    [CliCommandTest("backup cleanup")]
    public void Backup_cleanup_removes_previous_state_folders_older_than_30_days()
    {
        using var s = new CliSandbox();
        s.Time = new FixedTime(T0);
        var old = s.Dir + ".pre-restore-20260101-120000";
        var recent = s.Dir + ".pre-restore-20260225-120000";
        Directory.CreateDirectory(old); Directory.CreateDirectory(recent);
        try
        {
            var dry = s.Json("backup", "cleanup", "--dry-run");
            Assert.Equal(1, dry.GetProperty("folders").GetArrayLength());
            Assert.True(Directory.Exists(old));

            Assert.Equal(3, s.Run("backup", "cleanup").Code); // deleting needs --yes
            Assert.True(Directory.Exists(old));

            var done = s.Json("backup", "cleanup", "--yes");
            Assert.Equal(1, done.GetProperty("removed").GetInt32());
            Assert.False(Directory.Exists(old));
            Assert.True(Directory.Exists(recent));

            var all = s.Json("backup", "cleanup", "--days", "0", "--yes");
            Assert.Equal(1, all.GetProperty("removed").GetInt32());
            Assert.Contains("Keine", s.Ok("backup", "cleanup").Out);
        }
        finally { foreach (var d in new[] { old, recent }) try { Directory.Delete(d, true); } catch (DirectoryNotFoundException) { } }
    }

    // ---- idempotent add / delete ----

    [Fact]
    public void Add_if_not_exists_matches_company_and_zip_or_name_and_email()
    {
        using var s = new CliSandbox();
        var first = s.Json("contact", "add", "--company", "Muster GmbH", "--zip", "79100", "--city", "Freiburg", "--if-not-exists");
        Assert.True(first.GetProperty("created").GetBoolean());
        var id = first.GetProperty("id").GetInt64();

        var again = s.Json("contact", "add", "--company", "muster gmbh", "--zip", "79100", "--if-not-exists");
        Assert.False(again.GetProperty("created").GetBoolean());
        Assert.Equal(id, again.GetProperty("id").GetInt64());
        Assert.Contains("existiert bereits", s.Ok("contact", "add", "--company", "Muster GmbH", "--zip", "79100", "--if-not-exists").Out);

        var other = s.Json("contact", "add", "--company", "Muster GmbH", "--zip", "80331", "--if-not-exists");
        Assert.True(other.GetProperty("created").GetBoolean());

        var p = s.Json("contact", "add", "--last-name", "Kessler", "--first-name", "Jan", "--email", "jan@kessler.example.org", "--if-not-exists");
        var p2 = s.Json("contact", "add", "--last-name", "KESSLER", "--first-name", "jan", "--email", "JAN@kessler.example.org", "--if-not-exists");
        Assert.Equal(p.GetProperty("id").GetInt64(), p2.GetProperty("id").GetInt64());
        Assert.False(p2.GetProperty("created").GetBoolean());

        Assert.Equal(3, s.Json("contact", "list").GetArrayLength());
        // without the flag a duplicate is still created (unchanged behaviour)
        s.AddContact("--company", "Muster GmbH", "--zip", "79100");
        Assert.Equal(4, s.Json("contact", "list").GetArrayLength());
    }

    [Fact]
    public void Deleting_twice_is_not_an_error()
    {
        using var s = new CliSandbox();
        var id = s.AddContact("--last-name", "Doppelt").ToString();
        Assert.True(s.Json("contact", "delete", id, "--yes").GetProperty("deleted").GetBoolean());

        var again = s.Run("contact", "delete", id, "--yes");
        Assert.Equal(0, again.Code);
        Assert.Contains("bereits im Papierkorb", again.Out);
        var json = s.Json("contact", "delete", id, "--yes");
        Assert.False(json.GetProperty("deleted").GetBoolean());
        Assert.True(json.GetProperty("alreadyDeleted").GetBoolean());
        Assert.Equal(0, s.Run("contact", "delete", id).Code); // nothing to confirm: no --yes needed for a no-op
    }

    // ---- per person export ----

    [Fact]
    [CliCommandTest("contact export")]
    public void Contact_export_writes_a_zip_and_asks_before_overwriting()
    {
        using var s = new CliSandbox();
        var id = s.AddContact("--last-name", "Auskunft", "--first-name", "Eva", "--email", "eva@example.com").ToString();
        s.Ok("note", "add", id, "--text", "Vertraulich");
        var zip = s.OutFile("eva.zip");

        var r = s.Json("contact", "export", id, "--out", zip);
        Assert.Equal(zip, r.GetProperty("path").GetString());
        using (var archive = ZipFile.OpenRead(zip))
        {
            var json = new StreamReader(archive.GetEntry("contact.json")!.Open()).ReadToEnd();
            Assert.Contains("Auskunft", json);
            Assert.Contains("Vertraulich", json);
        }
        Assert.Equal(3, s.Run("contact", "export", id, "--out", zip).Code);
        s.Ok("contact", "export", id, "--out", zip, "--yes");
        Assert.Equal(1, s.Run("contact", "export", "9999", "--out", s.OutFile("x.zip")).Code);
        Assert.Equal(2, s.Run("contact", "export", id).Code);
    }

    // ---- version ----

    [Fact]
    public void Version_is_the_single_version_of_directory_build_props()
    {
        var props = File.ReadAllText(RepoFile("Directory.Build.props"));
        var expected = System.Text.RegularExpressions.Regex.Match(props, @"<Version>([^<]+)</Version>").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(expected), "Directory.Build.props needs one <Version>");

        using var s = new CliSandbox();
        Assert.Equal("Regard " + expected, s.Ok("--version").Out.Trim());
        Assert.Equal(expected, s.Json("--version").GetProperty("version").GetString());
        // no project may set its own version: all builds (App, CLI, Core) share the one above
        foreach (var csproj in Directory.GetFiles(RepoFile("src"), "*.csproj", SearchOption.AllDirectories))
            Assert.DoesNotContain("<Version>", File.ReadAllText(csproj));
    }

    private static string RepoFile(string relative, [System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));
}
