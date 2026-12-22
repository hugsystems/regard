using Microsoft.Data.Sqlite;

namespace Regard.Core.Tests;

/// <summary>The settings of the PC live in settings.json: they survive a restore, old database values are migrated, a damaged file is harmless.</summary>
public class SettingsFileTests : IDisposable
{
    private readonly TestEnv _env = new();
    private readonly string _target1 = Path.Combine(Path.GetTempPath(), "regard-set1-" + Guid.NewGuid().ToString("N"));
    private readonly string _target2 = Path.Combine(Path.GetTempPath(), "regard-set2-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        _env.Dispose();
        foreach (var d in new[] { _target1, _target2 })
            try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch (IOException) { }
    }

    private AutoBackupService Service() =>
        new(_env.Db, DataLocation.FromDirectory(_env.Dir), new BackupService(_env.Db), _env.Time, _target1);

    [Fact]
    public void Values_are_stored_as_flat_json_next_to_the_database_and_other_keys_survive_a_change()
    {
        var file = new SettingsFile(_env.Dir);
        file.Set("a.b", "1");
        file.Set("c", "two");
        file.Set("a.b", "3");
        Assert.Equal("3", file.Get("a.b"));
        Assert.Equal("two", file.Get("c"));
        Assert.Equal(Path.Combine(_env.Dir, "settings.json"), file.FilePath);
        Assert.Contains("\"a.b\": \"3\"", File.ReadAllText(file.FilePath));
        file.Set("c", null);
        Assert.Null(file.Get("c"));
    }

    [Fact]
    public void A_damaged_settings_file_reads_as_empty_and_can_be_written_again()
    {
        File.WriteAllText(Path.Combine(_env.Dir, "settings.json"), "{ this is not json");
        var file = new SettingsFile(_env.Dir);
        Assert.Null(file.Get("autobackup.keep"));
        file.Set("autobackup.keep", "5");
        Assert.Equal("5", new SettingsFile(_env.Dir).Get("autobackup.keep"));
    }

    [Fact]
    public async Task The_automatic_backup_settings_are_written_to_settings_json_and_not_to_the_database()
    {
        await Service().UpdateAsync(target: _target1, keep: 7);
        var file = new SettingsFile(_env.Dir);
        Assert.Equal(Path.GetFullPath(_target1), file.Get("autobackup.target"));
        Assert.Equal("7", file.Get("autobackup.keep"));
        Assert.Null(await MetaStore.GetAsync(_env.Db, "autobackup.target"));
    }

    [Fact]
    public async Task Values_that_an_earlier_version_kept_in_the_database_are_moved_and_deleted_there()
    {
        await MetaStore.SetAsync(_env.Db, "autobackup.target", _target2);
        await MetaStore.SetAsync(_env.Db, "autobackup.keep", "4");
        var s = await Service().GetSettingsAsync();
        Assert.Equal(_target2, s.Target);
        Assert.Equal(4, s.Keep);
        Assert.Equal("4", new SettingsFile(_env.Dir).Get("autobackup.keep"));
        Assert.Null(await MetaStore.GetAsync(_env.Db, "autobackup.target"));
        Assert.Null(await MetaStore.GetAsync(_env.Db, "autobackup.keep"));
    }

    [Fact]
    public async Task Restoring_an_old_backup_does_not_change_the_automatic_backup_target()
    {
        // an old backup that still carries the setting in its database (target 1)
        await MetaStore.SetAsync(_env.Db, "autobackup.target", _target1);
        var oldBackup = Path.Combine(_env.Dir + "-bk", "old.zip");
        await new BackupService(_env.Db).CreateAsync(oldBackup);

        // the user changes the target afterwards
        var svc = Service();
        await svc.UpdateAsync(target: _target2);
        Assert.Equal(Path.GetFullPath(_target2), (await svc.GetSettingsAsync()).Target);

        // restore the old backup into the same data folder
        SqliteConnection.ClearAllPools();
        await BackupService.RestoreAsync(oldBackup, _env.Dir, overwrite: true);

        Assert.True(File.Exists(Path.Combine(_env.Dir, "settings.json")));
        var db = RegardDatabase.Open(_env.Dir);
        var again = new AutoBackupService(db, DataLocation.FromDirectory(_env.Dir), new BackupService(db), _env.Time, _target1);
        Assert.Equal(Path.GetFullPath(_target2), (await again.GetSettingsAsync()).Target);   // unchanged: the old value in the backup is ignored
        Assert.Null(await MetaStore.GetAsync(db, "autobackup.target"));
        try { Directory.Delete(_env.Dir + "-bk", true); } catch (IOException) { }
    }

    [Fact]
    public void A_folder_with_only_settings_json_still_counts_as_empty_for_the_data_folder_guard()
    {
        var dir = Path.Combine(Path.GetTempPath(), "regard-guard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{}");
            Assert.Equal(DataFolderState.Empty, DataFolderGuard.Inspect(dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}
