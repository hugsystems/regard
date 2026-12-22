using Regard.Core.Backup;

namespace Regard.Core.Tests;

public class AutoBackupTests : IDisposable
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // these tests check the German texts

    private readonly TestEnv _env = new(new DateTimeOffset(2026, 6, 10, 10, 0, 0, TimeSpan.FromHours(2)));
    private readonly string _target = Path.Combine(Path.GetTempPath(), "regard-auto-" + Guid.NewGuid().ToString("N"));

    private AutoBackupService Service(string? target = null) =>
        new(_env.Db, DataLocation.FromDirectory(_env.Dir), new BackupService(_env.Db), _env.Time, target ?? _target);

    public void Dispose()
    {
        _env.Dispose();
        try { if (Directory.Exists(_target)) Directory.Delete(_target, true); } catch (IOException) { }
    }

    [Fact]
    public async Task Defaults_are_on_daily_keep_ten_and_the_suggested_target()
    {
        var s = await Service().GetSettingsAsync();
        Assert.True(s.Enabled);
        Assert.Equal(10, s.Keep);
        Assert.Equal(24, s.IntervalHours);
        Assert.Equal(_target, s.Target);
        Assert.Null(s.LastRunUtc);
        Assert.Null(s.LastResultOk);
    }

    [Fact]
    public void Default_target_is_documents_regard_backups_and_in_demo_a_sibling_of_the_demo_folder()
    {
        var real = AutoBackupService.DefaultTargetFor(new DataLocation(@"C:\Users\x\AppData\Local\Regard", false), @"C:\Users\x\Documents");
        Assert.Equal(@"C:\Users\x\Documents\Regard Backups", real);

        var demo = AutoBackupService.DefaultTargetFor(new DataLocation(@"C:\Users\x\AppData\Local\Regard\Demo", true), @"C:\Users\x\Documents");
        Assert.Equal(@"C:\Users\x\AppData\Local\Regard\Regard Demo Backups", demo);
        Assert.DoesNotContain("Documents", demo);
    }

    [Fact]
    public async Task First_run_is_due_and_creates_a_standard_named_zip()
    {
        var run = await Service().RunIfDueAsync();
        Assert.True(run.Ran);
        Assert.True(run.Ok, run.Message);
        Assert.Equal("regard-backup-2026-06-10_100000.zip", Path.GetFileName(run.Path));
        Assert.True(File.Exists(run.Path));

        var s = await Service().GetSettingsAsync();
        Assert.True(s.LastResultOk);
        Assert.Equal("regard-backup-2026-06-10_100000.zip", s.LastResultMessage);
        Assert.NotNull(s.LastRunUtc);
    }

    [Fact]
    public async Task Not_due_within_the_interval_but_due_after_it()
    {
        var svc = Service();
        Assert.True((await svc.RunIfDueAsync()).Ran);

        _env.Time.Set(_env.Time.GetLocalNow().AddHours(23));
        var early = await svc.RunIfDueAsync();
        Assert.False(early.Ran);
        Assert.True(early.Ok);
        Assert.Single(BackupRotation.List(_target));

        _env.Time.Set(_env.Time.GetLocalNow().AddHours(2));
        Assert.True((await svc.RunIfDueAsync()).Ran);
        Assert.Equal(2, BackupRotation.List(_target).Count);
    }

    [Fact]
    public async Task Custom_interval_is_respected()
    {
        var svc = Service();
        await svc.UpdateAsync(intervalHours: 1);
        Assert.True((await svc.RunIfDueAsync()).Ran);
        _env.Time.Set(_env.Time.GetLocalNow().AddMinutes(61));
        Assert.True((await svc.RunIfDueAsync()).Ran);
    }

    [Fact]
    public async Task Disabled_runs_nothing_but_run_now_still_works()
    {
        var svc = Service();
        await svc.UpdateAsync(enabled: false);
        var run = await svc.RunIfDueAsync();
        Assert.False(run.Ran);
        Assert.False(Directory.Exists(_target));

        var now = await svc.RunNowAsync();
        Assert.True(now.Ran && now.Ok);
        Assert.Single(BackupRotation.List(_target));
    }

    [Fact]
    public async Task Rotation_keeps_the_newest_ten_by_default()
    {
        var svc = Service();
        for (var i = 0; i < 13; i++)
        {
            var run = await svc.RunNowAsync();
            Assert.True(run.Ok, run.Message);
            _env.Time.Set(_env.Time.GetLocalNow().AddHours(25));
        }
        var files = BackupRotation.List(_target);
        Assert.Equal(10, files.Count);
        // the three oldest are gone: the first file left is the 4th run
        Assert.Equal("regard-backup-2026-06-13_130000.zip", Path.GetFileName(files[0]));
    }

    [Fact]
    public async Task Rotation_ignores_foreign_files_and_runs_in_the_same_minute_get_their_own_second()
    {
        Directory.CreateDirectory(_target);
        var foreign = Path.Combine(_target, "meine-datei.zip");
        File.WriteAllText(foreign, "x");
        var svc = Service();
        await svc.UpdateAsync(keep: 2);
        var seconds = 0;
        for (var i = 0; i < 4; i++)
        {
            _env.Time.Set(new DateTimeOffset(2026, 6, 10, 10, 0, seconds++, TimeSpan.FromHours(2)));
            Assert.True((await svc.RunNowAsync()).Ok);
        }
        Assert.True(File.Exists(foreign));
        var files = BackupRotation.List(_target);
        Assert.Equal(2, files.Count);
        Assert.Equal("regard-backup-2026-06-10_100002.zip", Path.GetFileName(files[0]));
        Assert.Equal("regard-backup-2026-06-10_100003.zip", Path.GetFileName(files[1]));
    }

    [Fact]
    public async Task Unwritable_target_records_the_error_and_does_not_throw()
    {
        var blocker = Path.Combine(Path.GetTempPath(), "regard-blocker-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocker, "i am a file, not a folder");
        try
        {
            var svc = Service(Path.Combine(blocker, "sub"));
            var run = await svc.RunIfDueAsync();
            Assert.True(run.Ran);
            Assert.False(run.Ok);
            Assert.False(string.IsNullOrWhiteSpace(run.Message));

            var s = await svc.GetSettingsAsync();
            Assert.False(s.LastResultOk);
            Assert.Null(s.LastRunUtc);   // only a success counts as "last backup"
            Assert.True(AutoBackupService.NeedsAttention(s, _env.Time.GetUtcNow()));
        }
        finally { File.Delete(blocker); }
    }

    [Fact]
    public async Task Failed_run_is_due_again_at_once_and_retries_as_soon_as_the_target_works()
    {
        var blocker = Path.Combine(Path.GetTempPath(), "regard-blocker-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocker, "x");
        try
        {
            var svc = Service(Path.Combine(blocker, "sub"));
            Assert.True((await svc.RunIfDueAsync()).Ran);
            // no waiting after a failure: the next call tries again (and fails again, visibly)
            var again = await svc.RunIfDueAsync();
            Assert.True(again.Ran);
            Assert.False(again.Ok);

            // the same data, a target that works now: the retry succeeds at once, without waiting for the interval or any back-off
            var fixedRun = await new AutoBackupService(_env.Db, DataLocation.FromDirectory(_env.Dir), new BackupService(_env.Db), _env.Time, _target).RunIfDueAsync();
            Assert.True(fixedRun.Ran && fixedRun.Ok, fixedRun.Message);
            Assert.Single(BackupRotation.List(_target));
        }
        finally { File.Delete(blocker); }
    }

    [Fact]
    public async Task A_failure_after_a_recent_success_is_not_hidden_by_the_interval()
    {
        var svc = Service();
        Assert.True((await svc.RunNowAsync()).Ok);                      // success: not due for 24 h
        Assert.False((await svc.RunIfDueAsync()).Ran);

        Directory.Delete(_target, true);
        File.WriteAllText(_target, "a file where the folder should be");   // the target breaks
        try
        {
            var failed = await svc.RunNowAsync();
            Assert.False(failed.Ok);
            var status = await svc.GetStatusAsync();
            Assert.True(status.Due);              // a failure never makes the next run "not due"
            Assert.True(status.NeedsAttention);
            var next = await svc.RunIfDueAsync();
            Assert.True(next.Ran);                // retried immediately, not skipped
            Assert.False(next.Ok);
        }
        finally { File.Delete(_target); }
    }

    [Fact]
    public async Task The_apps_scheduler_can_ask_for_a_back_off_after_a_failure_the_command_line_never_does()
    {
        var blocker = Path.Combine(Path.GetTempPath(), "regard-blocker-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocker, "x");
        try
        {
            var svc = Service(Path.Combine(blocker, "sub"));
            Assert.True((await svc.RunIfDueAsync(applyRetryBackoff: true)).Ran);
            Assert.False((await svc.RunIfDueAsync(applyRetryBackoff: true)).Ran);   // inside the 30 minutes
            _env.Time.Set(_env.Time.GetLocalNow().AddMinutes(31));
            Assert.True((await svc.RunIfDueAsync(applyRetryBackoff: true)).Ran);
        }
        finally { File.Delete(blocker); }
    }

    [Fact]
    public async Task Two_runs_in_the_same_second_get_different_files_and_the_older_is_never_overwritten()
    {
        var svc = Service();
        var first = await svc.RunNowAsync();
        var second = await svc.RunNowAsync();
        var third = await svc.RunNowAsync();
        Assert.True(first.Ok && second.Ok && third.Ok);
        Assert.Equal("regard-backup-2026-06-10_100000.zip", Path.GetFileName(first.Path));
        Assert.Equal("regard-backup-2026-06-10_100000-1.zip", Path.GetFileName(second.Path));
        Assert.Equal("regard-backup-2026-06-10_100000-2.zip", Path.GetFileName(third.Path));
        Assert.Equal(3, BackupRotation.List(_target).Count);
    }

    [Fact]
    public async Task Another_process_holding_the_lock_makes_the_run_wait_for_the_next_time_not_fail()
    {
        Directory.CreateDirectory(_target);
        using (var held = BackupLock.TryAcquire(_target))
        {
            Assert.NotNull(held);
            var run = await Service().RunNowAsync();
            Assert.False(run.Ran);
            Assert.True(run.Ok);
            Assert.Contains("läuft gerade", run.Message);
            Assert.Empty(BackupRotation.List(_target));
        }
        Assert.False(File.Exists(Path.Combine(_target, BackupLock.FileName)));   // released and removed
        Assert.True((await Service().RunNowAsync()).Ran);
    }

    [Fact]
    public async Task A_run_deletes_tmp_leftovers_older_than_an_hour_and_keeps_younger_ones()
    {
        Directory.CreateDirectory(_target);
        var old = Path.Combine(_target, "regard-backup-2026-01-01_030000.zip.tmp");
        var young = Path.Combine(_target, "regard-backup-2026-01-02_030000.zip.tmp");
        var foreign = Path.Combine(_target, "mein.zip.tmp");
        foreach (var f in new[] { old, young, foreign }) File.WriteAllText(f, "cut off");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-2));
        File.SetLastWriteTimeUtc(foreign, DateTime.UtcNow.AddHours(-2));

        Assert.True((await Service().RunNowAsync()).Ok);

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(young));
        Assert.True(File.Exists(foreign));
    }

    [Fact]
    public async Task Status_and_list_of_backups_for_the_settings_page()
    {
        var svc = Service();
        await svc.RunNowAsync();
        _env.Time.Set(_env.Time.GetLocalNow().AddHours(1));
        await svc.RunNowAsync();
        var files = await svc.ListBackupsAsync();
        Assert.Equal(2, files.Count);
        Assert.True(files[0].Created > files[1].Created);            // newest first
        Assert.All(files, f => Assert.True(f.Size > 0));
        Assert.Equal("regard-backup-2026-06-10_110000.zip", files[0].Name);

        var status = await svc.GetStatusAsync();
        Assert.False(status.Due);
        Assert.False(status.NeedsAttention);
    }

    [Fact]
    public async Task Saving_a_target_checks_it_relative_unreachable_and_read_only_targets_are_refused_in_german()
    {
        var svc = Service();
        var relative = await Assert.ThrowsAsync<RegardValidationException>(() => svc.UpdateAsync(target: "sicherungen\\heute"));
        Assert.Contains("vollständiger Pfad", relative.Message);
        var drive = await Assert.ThrowsAsync<RegardValidationException>(() => svc.UpdateAsync(target: "Q:\\gibt-es-nicht\\ordner"));
        Assert.Contains("nicht erreichbar", drive.Message);
        var file = Path.Combine(Path.GetTempPath(), "regard-file-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(file, "x");
        try
        {
            var asFolder = await Assert.ThrowsAsync<RegardValidationException>(() => svc.UpdateAsync(target: Path.Combine(file, "sub")));
            Assert.Contains("Datei", asFolder.Message);
        }
        finally { File.Delete(file); }
        Assert.Equal(_target, (await svc.GetSettingsAsync()).Target);   // nothing was saved
    }

    [Fact]
    public async Task The_error_in_last_result_is_german_without_type_names()
    {
        var blocker = Path.Combine(Path.GetTempPath(), "regard-blocker-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocker, "x");
        try
        {
            var svc = Service(Path.Combine(blocker, "sub"));
            var run = await svc.RunNowAsync();
            Assert.False(run.Ok);
            Assert.DoesNotContain("Exception", run.Message);
            Assert.DoesNotContain("Could not", run.Message);
            Assert.Equal(run.Message, (await svc.GetSettingsAsync()).LastResultMessage);
        }
        finally { File.Delete(blocker); }
    }

    [Fact]
    public async Task Target_inside_the_data_folder_is_refused_when_saving_and_when_running()
    {
        var svc = Service();
        var ex = await Assert.ThrowsAsync<RegardValidationException>(() => svc.UpdateAsync(target: Path.Combine(_env.Dir, "sicherungen")));
        Assert.Equal("Backup.Error.InsideDataFolder", ex.Key);

        var inside = Service(Path.Combine(_env.Dir, "attachments"));
        var run = await inside.RunNowAsync();
        Assert.False(run.Ok);
        Assert.Contains("Datenordner", run.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task Keep_outside_1_to_100_is_rejected(int keep)
    {
        await Assert.ThrowsAsync<RegardValidationException>(() => Service().UpdateAsync(keep: keep));
    }

    [Fact]
    public async Task Interval_outside_range_is_rejected()
    {
        await Assert.ThrowsAsync<RegardValidationException>(() => Service().UpdateAsync(intervalHours: 0));
    }

    [Fact]
    public async Task Settings_survive_a_new_service_instance()
    {
        var other = Path.Combine(Path.GetTempPath(), "regard-auto-other-" + Guid.NewGuid().ToString("N"));
        await Service().UpdateAsync(enabled: false, target: other, keep: 3, intervalHours: 12);
        var s = await Service().GetSettingsAsync();
        Assert.False(s.Enabled);
        Assert.Equal(other, s.Target);
        Assert.Equal(3, s.Keep);
        Assert.Equal(12, s.IntervalHours);
    }

    [Fact]
    public async Task Attention_when_the_last_success_is_older_than_three_days_but_not_when_off_or_never_run()
    {
        var svc = Service();
        var start = _env.Time.GetUtcNow();
        Assert.False(AutoBackupService.NeedsAttention(await svc.GetSettingsAsync(), start));   // never ran: the app runs it a minute after start

        await svc.RunNowAsync();
        var s = await svc.GetSettingsAsync();
        Assert.False(AutoBackupService.NeedsAttention(s, start.AddDays(2)));
        Assert.True(AutoBackupService.NeedsAttention(s, start.AddDays(3).AddMinutes(1)));

        await svc.UpdateAsync(enabled: false);
        Assert.False(AutoBackupService.NeedsAttention(await svc.GetSettingsAsync(), start.AddDays(30)));
    }

    [Fact]
    public async Task Attention_threshold_grows_with_a_long_interval()
    {
        var svc = Service();
        await svc.UpdateAsync(intervalHours: 24 * 7);
        await svc.RunNowAsync();
        var s = await svc.GetSettingsAsync();
        Assert.False(AutoBackupService.NeedsAttention(s, _env.Time.GetUtcNow().AddDays(10)));
        Assert.True(AutoBackupService.NeedsAttention(s, _env.Time.GetUtcNow().AddDays(15)));
    }

    [Fact]
    public async Task Cancelled_run_does_not_throw_and_records_nothing()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var run = await Service().RunIfDueAsync(cts.Token);
        Assert.False(run.Ok);
        Assert.Null((await Service().GetSettingsAsync()).LastResultOk);
    }

    [Fact]
    public async Task The_zip_is_a_real_backup_that_restores()
    {
        await _env.Contacts.CreateAsync(new Regard.Core.Models.Contact { LastName = "Muster" });
        var run = await Service().RunNowAsync();
        Assert.True(run.Ok, run.Message);
        using var zip = System.IO.Compression.ZipFile.OpenRead(run.Path!);
        Assert.NotNull(zip.GetEntry(BackupService.DatabaseEntry));
    }
}
