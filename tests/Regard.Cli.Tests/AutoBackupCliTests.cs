using Regard.Core.Backup;

namespace Regard.Cli.Tests;

public class AutoBackupCliTests : IDisposable
{
    private readonly CliSandbox _box = new();
    private readonly string _target;

    public AutoBackupCliTests()
    {
        _target = _box.OutFile("auto");
        _box.Time = new FixedTime(new DateTimeOffset(2026, 7, 1, 8, 0, 0, TimeSpan.FromHours(2)));
    }

    public void Dispose() => _box.Dispose();

    private void Minute() => ((FixedTime)_box.Time).Now = ((FixedTime)_box.Time).Now.AddMinutes(1);

    // ---- backup auto ----

    [Fact]
    [CliCommandTest("backup auto")]
    public void Auto_shows_the_defaults_on_daily_keep_ten()
    {
        var j = _box.Json("backup", "auto");
        Assert.True(j.GetProperty("enabled").GetBoolean());
        Assert.Equal(10, j.GetProperty("keep").GetInt32());
        Assert.Equal(24, j.GetProperty("intervalHours").GetInt32());
        Assert.EndsWith("Regard Backups", j.GetProperty("target").GetString());
        var human = _box.Ok("backup", "auto").Out;
        Assert.Contains("Automatische Sicherung: an", human);
        Assert.Contains("die letzten 10", human);
    }

    [Fact]
    [CliCommandTest("backup auto")]
    public void Auto_changes_are_saved_and_checked()
    {
        var j = _box.Json("backup", "auto", "--target", _target, "--keep", "3", "--interval-hours", "12", "--disable");
        Assert.False(j.GetProperty("enabled").GetBoolean());
        Assert.Equal(_target, j.GetProperty("target").GetString());
        Assert.Equal(3, j.GetProperty("keep").GetInt32());
        Assert.Equal(12, j.GetProperty("intervalHours").GetInt32());
        // persisted for the next run of the program
        Assert.False(_box.Json("backup", "auto").GetProperty("enabled").GetBoolean());
        Assert.True(_box.Json("backup", "auto", "--enable").GetProperty("enabled").GetBoolean());

        Assert.Equal(2, _box.Run("backup", "auto", "--keep", "0").Code);
        Assert.Equal(2, _box.Run("backup", "auto", "--keep", "101").Code);
        Assert.Equal(2, _box.Run("backup", "auto", "--keep", "abc").Code);
        Assert.Equal(2, _box.Run("backup", "auto", "--interval-hours", "0").Code);
        Assert.Equal(2, _box.Run("backup", "auto", "--enable", "--disable").Code);
        var inside = _box.Run("backup", "auto", "--target", Path.Combine(_box.Dir, "backups"));
        Assert.Equal(2, inside.Code);
        Assert.Contains("Datenordner", inside.Err);
    }

    [Fact]
    [CliCommandTest("backup auto run")]
    public void Run_creates_a_backup_when_due_and_not_again_before_the_interval()
    {
        _box.Ok("backup", "auto", "--target", _target);
        var first = _box.Json("backup", "auto", "run");
        Assert.True(first.GetProperty("ran").GetBoolean());
        var path = first.GetProperty("path").GetString()!;
        Assert.Equal("regard-backup-2026-07-01_080000.zip", Path.GetFileName(path));
        Assert.True(File.Exists(path));

        var second = _box.Json("backup", "auto", "run");
        Assert.False(second.GetProperty("ran").GetBoolean());
        Assert.Single(BackupRotation.List(_target));

        var shown = _box.Json("backup", "auto");
        Assert.StartsWith("ok: regard-backup-2026-07-01_080000.zip", shown.GetProperty("lastResult").GetString());
    }

    [Fact]
    [CliCommandTest("backup auto run")]
    public void Run_force_four_times_with_keep_three_leaves_the_newest_three()
    {
        _box.Ok("backup", "auto", "--target", _target, "--keep", "3");
        for (var i = 0; i < 4; i++)
        {
            var r = _box.Json("backup", "auto", "run", "--force");
            Assert.True(r.GetProperty("ok").GetBoolean());
            if (i == 3) Assert.Single(r.GetProperty("removed").EnumerateArray());
            Minute();
        }
        var files = BackupRotation.List(_target).Select(Path.GetFileName).ToList();
        Assert.Equal(["regard-backup-2026-07-01_080100.zip", "regard-backup-2026-07-01_080200.zip", "regard-backup-2026-07-01_080300.zip"], files);
    }

    [Fact]
    [CliCommandTest("backup auto run")]
    public void Run_with_the_feature_off_does_nothing_but_force_still_backs_up()
    {
        _box.Ok("backup", "auto", "--target", _target, "--disable");
        Assert.False(_box.Json("backup", "auto", "run").GetProperty("ran").GetBoolean());
        Assert.Empty(BackupRotation.List(_target));
        Assert.True(_box.Json("backup", "auto", "run", "--force").GetProperty("ran").GetBoolean());
        Assert.Single(BackupRotation.List(_target));
    }

    [Fact]
    [CliCommandTest("backup auto run")]
    public void Run_with_an_unwritable_target_fails_with_exit_1_and_records_the_error()
    {
        _box.Ok("backup", "auto", "--target", _target);   // fine when it is set ...
        File.WriteAllText(_target, "a file where the folder should be");   // ... and broken when it runs
        var r = _box.Run("backup", "auto", "run");
        Assert.Equal(1, r.Code);
        Assert.Contains("fehlgeschlagen", r.Err);
        Assert.StartsWith("error: ", _box.Json("backup", "auto").GetProperty("lastResult").GetString());
    }

    [Fact]
    [CliCommandTest("backup create")]
    public void Backup_create_keep_uses_the_shared_rotation_and_ignores_foreign_zips()
    {
        var foreign = Path.Combine(_target, "andere.zip");
        Directory.CreateDirectory(_target);
        File.WriteAllText(foreign, "x");
        for (var i = 0; i < 3; i++)
        {
            _box.Ok("backup", "create", "--out", _target + Path.DirectorySeparatorChar, "--keep", "2");
            Minute();
        }
        Assert.Equal(2, BackupRotation.List(_target).Count);
        Assert.True(File.Exists(foreign));
    }

    // ---- check: categories, ignore ----

    [Fact]
    [CliCommandTest("check")]
    [CliCommandTest("check ignore")]
    [CliCommandTest("check unignore")]
    public void Check_separates_care_hints_and_ignore_hides_an_issue_until_unignored()
    {
        var id = _box.AddContact("--last-name", "Ohnemail", "--first-name", "Max", "--company", "Muster GmbH", "--phone", "0761 111222");
        var before = _box.Json("check", "--limit", "0");
        var issues = before.GetProperty("issues").EnumerateArray().ToList();
        var missing = issues.Single(i => i.GetProperty("kind").GetString() == "missingEmail");
        Assert.Equal("dataQuality", missing.GetProperty("category").GetString());
        Assert.Equal("Muster GmbH", missing.GetProperty("company").GetString());
        Assert.Equal("0761 111222", missing.GetProperty("phone").GetString());
        Assert.True(before.GetProperty("score").GetInt32() < 100);
        Assert.Contains("Datenqualität", _box.Ok("check").Out);

        var ignore = _box.Json("check", "ignore", id.ToString(), "MissingEmail");
        Assert.True(ignore.GetProperty("ignored").GetBoolean());
        var after = _box.Json("check", "--limit", "0");
        Assert.DoesNotContain(after.GetProperty("issues").EnumerateArray(), i => i.GetProperty("kind").GetString() == "missingEmail");
        Assert.Equal(1, after.GetProperty("ignoredCount").GetInt32());
        Assert.True(after.GetProperty("score").GetInt32() > before.GetProperty("score").GetInt32());

        var all = _box.Json("check", "--include-ignored", "--limit", "0");
        var shown = all.GetProperty("issues").EnumerateArray().Single(i => i.GetProperty("kind").GetString() == "missingEmail");
        Assert.True(shown.GetProperty("ignored").GetBoolean());
        Assert.Contains("(ignoriert)", _box.Ok("check", "--include-ignored", "--limit", "0").Out);

        Assert.True(_box.Json("check", "unignore", id.ToString(), "MissingEmail").GetProperty("changed").GetBoolean());
        Assert.False(_box.Json("check", "unignore", id.ToString(), "MissingEmail").GetProperty("changed").GetBoolean());
        Assert.Contains(_box.Json("check", "--limit", "0").GetProperty("issues").EnumerateArray(), i => i.GetProperty("kind").GetString() == "missingEmail");
    }

    [Fact]
    [CliCommandTest("check ignore")]
    public void Check_ignore_refuses_unknown_kind_and_unknown_contact()
    {
        var id = _box.AddContact("--last-name", "X");
        Assert.Equal(2, _box.Run("check", "ignore", id.ToString(), "Quatsch").Code);
        Assert.Equal(1, _box.Run("check", "ignore", "9999", "MissingEmail").Code);
        Assert.Equal(2, _box.Run("check", "ignore", id.ToString()).Code);
    }

    // ---- settings holidays ----

    [Fact]
    [CliCommandTest("settings holidays")]
    public void Holidays_default_to_BW_can_be_set_and_listed()
    {
        var j = _box.Json("settings", "holidays");
        Assert.Equal("BW", j.GetProperty("region").GetString());
        Assert.Contains(j.GetProperty("holidays").EnumerateArray(), h => h.GetProperty("name").GetString() == "Fronleichnam");

        var by = _box.Json("settings", "holidays", "--region", "NI");
        Assert.Equal("NI", by.GetProperty("region").GetString());
        Assert.DoesNotContain(by.GetProperty("holidays").EnumerateArray(), h => h.GetProperty("name").GetString() == "Fronleichnam");
        Assert.Equal("NI", _box.Json("settings", "holidays").GetProperty("region").GetString());

        Assert.Equal(2, _box.Run("settings", "holidays", "--region", "Atlantis").Code);
        Assert.Equal(16, _box.Json("settings", "holidays", "--list").GetArrayLength());
        Assert.Contains("Niedersachsen", _box.Ok("settings", "holidays").Out);
    }
}
