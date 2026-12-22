using Regard.Core.Backup;

namespace Regard.Cli.Tests;

/// <summary>R3 safety fixes seen from the command line: restore, automatic backup failures, data folder typos, target checks.</summary>
public class BackupSafetyCliTests : IDisposable
{
    private readonly CliSandbox _box = new();
    private readonly string _target;
    private static readonly DateTimeOffset T0 = new(2026, 7, 1, 8, 0, 0, TimeSpan.FromHours(2));

    public BackupSafetyCliTests()
    {
        _target = _box.OutFile("auto");
        _box.Time = new FixedTime(T0);
    }

    public void Dispose() => _box.Dispose();

    private void Advance(TimeSpan by) => ((FixedTime)_box.Time).Now = ((FixedTime)_box.Time).Now.Add(by);

    /// <summary>Runs without --data-dir (the sandbox always adds one) and with the given environment.</summary>
    private static CliResult RunWithEnv(Func<string, string?> getEnv, params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = CliEntry.Run(args, o, e, new CliEnvironment { GetEnv = name => name == "REGARD_LANG" ? "de" : getEnv(name) });
        return new CliResult(code, o.ToString(), e.ToString());
    }

    // ---- N1: restore never deletes foreign data ----

    [Fact]
    [CliCommandTest("backup restore")]
    public void Restore_into_a_folder_with_foreign_files_is_refused_with_exit_1_and_nothing_changes()
    {
        _box.AddContact("--last-name", "Gesichert");
        var zip = _box.OutFile("gut.zip");
        _box.Ok("backup", "create", "--out", zip);

        var victim = _box.OutFile("victim");
        Directory.CreateDirectory(Path.Combine(victim, "sub"));
        File.WriteAllText(Path.Combine(victim, "important.txt"), "wichtig");
        File.WriteAllText(Path.Combine(victim, "sub", "b.txt"), "auch");

        foreach (var extra in new[] { Array.Empty<string>(), ["--overwrite", "--yes"], ["--create"] })
        {
            var r = new CliSandboxRunner(victim).Run(["backup", "restore", "--from", zip, .. extra]);
            Assert.Equal(1, r.Code);
            Assert.Contains("nicht zu Regard", r.Err);
        }
        Assert.Equal("wichtig", File.ReadAllText(Path.Combine(victim, "important.txt")));
        Assert.Equal("auch", File.ReadAllText(Path.Combine(victim, "sub", "b.txt")));
        Assert.False(File.Exists(Path.Combine(victim, "regard.db")));
        Assert.DoesNotContain(Directory.EnumerateDirectories(_box.OutDir), d => Path.GetFileName(d).StartsWith("victim."));   // no staging or pre-restore folder
    }

    private sealed class CliSandboxRunner(string dataDir)
    {
        public CliResult Run(string[] args)
        {
            var o = new StringWriter();
            var e = new StringWriter();
            var code = CliEntry.Run(["--data-dir", dataDir, .. args], o, e, new CliEnvironment { GetEnv = name => name == "REGARD_LANG" ? "de" : null });
            return new CliResult(code, o.ToString(), e.ToString());
        }
    }

    [Fact]
    [CliCommandTest("backup restore")]
    public void Restore_into_a_new_folder_and_into_a_regard_folder_with_overwrite_still_work()
    {
        _box.AddContact("--last-name", "Gesichert");
        var zip = _box.OutFile("gut.zip");
        _box.Ok("backup", "create", "--out", zip);

        var fresh = _box.OutFile("neu");
        var r = new CliSandboxRunner(fresh).Run(["backup", "restore", "--from", zip]);
        Assert.Equal(0, r.Code);
        Assert.Contains("wiederhergestellt", r.Out);

        var again = new CliSandboxRunner(fresh).Run(["backup", "restore", "--from", zip]);   // now it holds data
        Assert.Equal(1, again.Code);
        Assert.Contains("--overwrite --yes", again.Err);
        Assert.Equal(0, new CliSandboxRunner(fresh).Run(["backup", "restore", "--from", zip, "--overwrite", "--yes"]).Code);
    }

    // ---- N1 (cli): a failed automatic backup is not masked ----

    [Fact]
    [CliCommandTest("backup auto run")]
    public void A_failed_run_exits_1_every_time_and_the_next_run_after_the_fix_works_at_once()
    {
        _box.Ok("backup", "auto", "--target", _target);
        File.WriteAllText(_target, "a file where the folder should be");

        var first = _box.Run("backup", "auto", "run");
        Assert.Equal(1, first.Code);
        Assert.Contains("fehlgeschlagen", first.Err);

        // five minutes later, as a scheduled task would repeat: still exit 1, not "nothing due" with exit 0
        Advance(TimeSpan.FromMinutes(5));
        var second = _box.Run("backup", "auto", "run");
        Assert.Equal(1, second.Code);
        Assert.DoesNotContain("noch keine Sicherung fällig", second.Err + second.Out);

        // the target is fixed: the very next run backs up (no waiting, no --force)
        File.Delete(_target);
        Advance(TimeSpan.FromMinutes(5));
        var third = _box.Json("backup", "auto", "run");
        Assert.True(third.GetProperty("ran").GetBoolean());
        Assert.True(third.GetProperty("ok").GetBoolean());
        Assert.Single(BackupRotation.List(_target));
    }

    [Fact]
    [CliCommandTest("backup auto run")]
    public void A_failed_run_with_json_prints_one_object_with_the_error_and_exits_1()
    {
        _box.Ok("backup", "auto", "--target", _target);
        File.WriteAllText(_target, "x");
        var r = _box.Run("backup", "auto", "run", "--json");
        Assert.Equal(1, r.Code);
        var j = r.Json();   // one document: a second JSON object after it would not parse
        Assert.False(j.GetProperty("ok").GetBoolean());
        Assert.Equal(1, j.GetProperty("exitCode").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(j.GetProperty("message").GetString()));
    }

    [Fact]
    [CliCommandTest("backup auto status")]
    public void Status_is_ok_before_the_first_run_exit_4_after_a_failure_and_ok_again_after_a_success()
    {
        _box.Ok("backup", "auto", "--target", _target);

        var fresh = _box.Run("backup", "auto", "status", "--json");
        Assert.Equal(0, fresh.Code);
        var j0 = fresh.Json();
        Assert.True(j0.GetProperty("due").GetBoolean());               // nothing ran yet: one is due
        Assert.False(j0.GetProperty("needsAttention").GetBoolean());   // but nobody has to look yet
        Assert.Equal(0, j0.GetProperty("backups").GetInt32());

        File.WriteAllText(_target, "x");
        Assert.Equal(1, _box.Run("backup", "auto", "run").Code);
        var bad = _box.Run("backup", "auto", "status", "--json");
        Assert.Equal(4, bad.Code);                                      // needs attention
        var j1 = bad.Json();
        Assert.True(j1.GetProperty("needsAttention").GetBoolean());
        Assert.True(j1.GetProperty("due").GetBoolean());
        Assert.StartsWith("error: ", j1.GetProperty("lastResult").GetString());
        Assert.False(string.IsNullOrWhiteSpace(j1.GetProperty("targetError").GetString()));
        Assert.Equal(4, _box.Run("backup", "auto", "status").Code);
        Assert.Contains("Achtung", _box.Run("backup", "auto", "status").Out);

        File.Delete(_target);
        Assert.Equal(0, _box.Run("backup", "auto", "run").Code);
        var ok = _box.Run("backup", "auto", "status", "--json");
        Assert.Equal(0, ok.Code);
        var j2 = ok.Json();
        Assert.False(j2.GetProperty("needsAttention").GetBoolean());
        Assert.False(j2.GetProperty("due").GetBoolean());
        Assert.Equal(1, j2.GetProperty("backups").GetInt32());
        Assert.Equal("regard-backup-2026-07-01_080000.zip", j2.GetProperty("newest").GetString());
    }

    [Fact]
    [CliCommandTest("backup auto status")]
    public void Status_exit_4_also_when_the_last_success_is_older_than_three_days()
    {
        _box.Ok("backup", "auto", "--target", _target);
        Assert.Equal(0, _box.Run("backup", "auto", "run").Code);
        Advance(TimeSpan.FromDays(2));
        Assert.Equal(0, _box.Run("backup", "auto", "status").Code);
        Advance(TimeSpan.FromDays(2));
        var late = _box.Run("backup", "auto", "status", "--json");
        Assert.Equal(4, late.Code);
        Assert.True(late.Json().GetProperty("needsAttention").GetBoolean());
    }

    [Fact]
    [CliCommandTest("backup auto")]
    public void Auto_json_carries_due_and_needs_attention_for_monitoring()
    {
        var j = _box.Json("backup", "auto");
        Assert.True(j.TryGetProperty("due", out _));
        Assert.True(j.TryGetProperty("needsAttention", out _));
        Assert.True(j.TryGetProperty("warnings", out _));
    }

    // ---- N3: target validation ----

    [Fact]
    [CliCommandTest("backup auto")]
    public void A_target_that_cannot_work_is_refused_and_not_saved()
    {
        var before = _box.Json("backup", "auto").GetProperty("target").GetString();

        var relative = _box.Run("backup", "auto", "--target", "sicherungen\\heute");
        Assert.Equal(1, relative.Code);
        Assert.Contains("vollständiger Pfad", relative.Err);

        var drive = Enumerable.Range('Q', 9).Select(c => (char)c + ":\\").FirstOrDefault(d => !Directory.Exists(d));
        if (drive != null)
        {
            var missing = _box.Run("backup", "auto", "--target", drive + "regard");
            Assert.Equal(1, missing.Code);
            Assert.Contains("nicht erreichbar", missing.Err);
        }

        var file = _box.OutFile("eine-datei.txt");
        File.WriteAllText(file, "x");
        var notAFolder = _box.Run("backup", "auto", "--target", file);
        Assert.Equal(1, notAFolder.Code);
        Assert.Contains("Datei", notAFolder.Err);

        var inside = _box.Run("backup", "auto", "--target", Path.Combine(_box.Dir, "sicherungen"));
        Assert.Equal(2, inside.Code);   // a usage error, as before
        Assert.Contains("Datenordner", inside.Err);

        Assert.Equal(before, _box.Json("backup", "auto").GetProperty("target").GetString());
    }

    [Fact]
    [CliCommandTest("backup auto")]
    public void A_target_on_the_same_drive_is_saved_with_a_warning()
    {
        var r = _box.Run("backup", "auto", "--target", _target);
        Assert.Equal(0, r.Code);
        Assert.Contains("derselben Festplatte", r.Err);
        var j = _box.Json("backup", "auto", "--target", _target);
        var w = j.GetProperty("warnings").EnumerateArray().Single(x => x.GetProperty("kind").GetString() == "sameDrive");
        Assert.Contains("derselben Festplatte", w.GetProperty("message").GetString());
    }

    [Fact]
    [CliCommandTest("backup auto run")]
    public void The_error_stored_as_last_result_is_german_without_a_type_name()
    {
        _box.Ok("backup", "auto", "--target", _target);
        File.WriteAllText(_target, "x");
        _box.Run("backup", "auto", "run");
        var last = _box.Json("backup", "auto").GetProperty("lastResult").GetString()!;
        Assert.StartsWith("error: ", last);
        Assert.DoesNotContain("Exception", last);
        Assert.DoesNotContain("Could not", last);
    }

    // ---- N2: REGARD_DATA_DIR is protected like --data-dir ----

    [Fact]
    [CliCommandTest("stats")]
    public void A_typo_in_the_environment_variable_is_exit_1_and_creates_nothing()
    {
        var typo = Path.Combine(_box.OutDir, "envtypo");
        var r = RunWithEnv(n => n == "REGARD_DATA_DIR" ? typo : null, "stats");
        Assert.Equal(1, r.Code);
        Assert.Contains("REGARD_DATA_DIR", r.Err);
        Assert.Contains("--create", r.Err);
        Assert.False(Directory.Exists(typo));

        var json = RunWithEnv(n => n == "REGARD_DATA_DIR" ? typo : null, "stats", "--json");
        Assert.Equal(1, json.Code);
        Assert.Equal(1, json.Json().GetProperty("exitCode").GetInt32());
        Assert.False(Directory.Exists(typo));

        // a backup of an empty database "succeeds" – exactly what must not happen from a scheduled task
        Assert.Equal(1, RunWithEnv(n => n == "REGARD_DATA_DIR" ? typo : null, "backup", "auto", "run", "--force").Code);
        Assert.False(Directory.Exists(typo));
    }

    [Fact]
    [CliCommandTest("stats")]
    public void With_create_the_environment_folder_is_made_and_an_existing_regard_folder_just_works()
    {
        var fresh = Path.Combine(_box.OutDir, "envneu");
        var made = RunWithEnv(n => n == "REGARD_DATA_DIR" ? fresh : null, "stats", "--create");
        Assert.Equal(0, made.Code);
        Assert.True(File.Exists(Path.Combine(fresh, "regard.db")));

        var existing = RunWithEnv(n => n == "REGARD_DATA_DIR" ? _box.Dir : null, "stats");
        Assert.Equal(0, existing.Code);
        SqliteCleanup();
    }

    [Fact]
    [CliCommandTest("stats")]
    public void An_empty_or_foreign_environment_folder_is_refused_too()
    {
        var empty = _box.OutFile("leer");
        Directory.CreateDirectory(empty);
        Assert.Equal(1, RunWithEnv(n => n == "REGARD_DATA_DIR" ? empty : null, "stats").Code);
        Assert.False(File.Exists(Path.Combine(empty, "regard.db")));

        var foreign = _box.OutFile("fremd");
        Directory.CreateDirectory(foreign);
        File.WriteAllText(Path.Combine(foreign, "x.txt"), "x");
        var r = RunWithEnv(n => n == "REGARD_DATA_DIR" ? foreign : null, "stats");
        Assert.Equal(1, r.Code);
        Assert.Contains("keine Regard-Daten", r.Err);
        Assert.False(File.Exists(Path.Combine(foreign, "regard.db")));
    }

    private static void SqliteCleanup() => Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

    // ---- backup create: unique names ----

    [Fact]
    [CliCommandTest("backup create")]
    public void Backups_into_a_folder_in_the_same_second_get_a_counter_and_keep_sorts_by_time()
    {
        var folder = _target + Path.DirectorySeparatorChar;
        for (var i = 0; i < 3; i++) _box.Ok("backup", "create", "--out", folder);
        var names = BackupRotation.List(_target).Select(Path.GetFileName).ToList();
        Assert.Equal(["regard-backup-2026-07-01_080000.zip", "regard-backup-2026-07-01_080000-1.zip", "regard-backup-2026-07-01_080000-2.zip"], names);

        _box.Ok("backup", "create", "--out", folder, "--keep", "2");
        Assert.Equal(2, BackupRotation.List(_target).Count);
        Assert.Contains("regard-backup-2026-07-01_080000-3.zip", BackupRotation.List(_target).Select(Path.GetFileName));
    }
}
