namespace Regard.Core.Tests;

public class BackupFileNameTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "regard-names-" + Guid.NewGuid().ToString("N"));

    public BackupFileNameTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static readonly DateTimeOffset T = new(2026, 3, 2, 8, 5, 7, TimeSpan.FromHours(1));

    private string Touch(string name)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllText(p, "x");
        return p;
    }

    [Fact]
    public void New_names_carry_the_seconds_and_old_names_are_still_recognised()
    {
        Assert.Equal("regard-backup-2026-03-02_080507.zip", BackupRotation.FileNameWithSeconds(T));
        Assert.Equal("regard-backup-2026-03-02_0805.zip", BackupRotation.FileName(T));
        foreach (var name in new[] { "regard-backup-2026-03-02_0805.zip", "regard-backup-2026-03-02_0805-07.zip", "regard-backup-2026-03-02_080507.zip", "regard-backup-2026-03-02_080507-3.zip", "REGARD-BACKUP-2026-03-02_0805.ZIP" })
            Assert.True(BackupRotation.IsStandardName(name), name);
        foreach (var name in new[] { "regard-backup-2026-13-02_0805.zip", "regard-backup-2026-03-02_2561.zip", "meine.zip", "regard-backup-2026-03-02.zip", "regard-backup-2026-03-02_0805.zip.tmp", "x-regard-backup-2026-03-02_0805.zip" })
            Assert.False(BackupRotation.IsStandardName(name), name);
    }

    [Fact]
    public void Unique_name_counts_up_when_the_name_is_taken_and_never_returns_an_existing_file()
    {
        Assert.Equal("regard-backup-2026-03-02_080507.zip", BackupRotation.UniqueFileName(_dir, T));
        Touch("regard-backup-2026-03-02_080507.zip");
        Assert.Equal("regard-backup-2026-03-02_080507-1.zip", BackupRotation.UniqueFileName(_dir, T));
        Touch("regard-backup-2026-03-02_080507-1.zip");
        Touch("regard-backup-2026-03-02_080507-2.zip.tmp");   // a backup still being written holds its name too
        Assert.Equal("regard-backup-2026-03-02_080507-3.zip", BackupRotation.UniqueFileName(_dir, T));
    }

    [Fact]
    public void Order_is_the_parsed_time_not_the_text_old_and_new_names_and_the_counter_mix_correctly()
    {
        // the review's case: "..._1725.zip" and "..._1725-00.zip" were sorted by the same key
        var names = new[]
        {
            "regard-backup-2026-03-02_080507-2.zip", "regard-backup-2026-03-02_0805.zip", "regard-backup-2026-03-02_080507.zip",
            "regard-backup-2026-03-02_0805-30.zip", "regard-backup-2026-03-02_080507-10.zip", "regard-backup-2026-03-01_235959.zip",
            "regard-backup-2026-03-02_0805-00.zip",
        };
        foreach (var n in names) Touch(n);
        var order = BackupRotation.List(_dir).Select(Path.GetFileName).ToList();
        Assert.Equal(
        [
            "regard-backup-2026-03-01_235959.zip",
            "regard-backup-2026-03-02_0805-00.zip",       // 08:05:00 twice: the order of equal times is the name
            "regard-backup-2026-03-02_0805.zip",
            "regard-backup-2026-03-02_080507.zip",
            "regard-backup-2026-03-02_080507-2.zip",
            "regard-backup-2026-03-02_080507-10.zip",     // 10 after 2, not before
            "regard-backup-2026-03-02_0805-30.zip",       // 08:05:30
        ], order);
    }

    [Fact]
    public void Rotation_deletes_the_oldest_by_time_never_the_protected_or_foreign_files()
    {
        foreach (var n in new[] { "regard-backup-2026-03-01_0805.zip", "regard-backup-2026-03-02_080500.zip", "regard-backup-2026-03-02_080500-1.zip", "regard-backup-2026-03-03_080500.zip" })
            Touch(n);
        var foreign = Touch("andere.zip");
        var newest = Path.Combine(_dir, "regard-backup-2026-03-03_080500.zip");

        var removed = BackupRotation.Rotate(_dir, 2, protect: newest).Select(Path.GetFileName).ToList();

        Assert.Equal(["regard-backup-2026-03-01_0805.zip", "regard-backup-2026-03-02_080500.zip"], removed);
        Assert.True(File.Exists(foreign));
        Assert.Equal(["regard-backup-2026-03-02_080500-1.zip", "regard-backup-2026-03-03_080500.zip"], BackupRotation.List(_dir).Select(Path.GetFileName));
    }

    [Fact]
    public void ListFiles_is_newest_first_with_size_and_time_from_the_name()
    {
        Touch("regard-backup-2026-03-01_0805.zip");
        Touch("regard-backup-2026-03-03_080500.zip");
        var files = BackupRotation.ListFiles(_dir);
        Assert.Equal(2, files.Count);
        Assert.Equal("regard-backup-2026-03-03_080500.zip", files[0].Name);
        Assert.Equal(new DateTime(2026, 3, 3, 8, 5, 0), files[0].Created.DateTime);
        Assert.Equal(1, files[0].Size);
        Assert.Empty(BackupRotation.ListFiles(Path.Combine(_dir, "gibt-es-nicht")));
    }

    [Fact]
    public void Tmp_leftovers_older_than_an_hour_go_young_and_foreign_ones_stay()
    {
        var old = Touch("regard-backup-2026-03-01_0805.zip.tmp");
        var young = Touch("regard-backup-2026-03-02_080500.zip.tmp");
        var foreign = Touch("x.zip.tmp");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-3));
        File.SetLastWriteTimeUtc(foreign, DateTime.UtcNow.AddHours(-3));

        var removed = BackupRotation.CleanupTempLeftovers(_dir);

        Assert.Equal([old], removed);
        Assert.True(File.Exists(young));
        Assert.True(File.Exists(foreign));
    }

    [Fact]
    public void The_lock_is_exclusive_released_on_dispose_and_a_stale_leftover_is_taken_over()
    {
        var first = BackupLock.TryAcquire(_dir);
        Assert.NotNull(first);
        Assert.Null(BackupLock.TryAcquire(_dir));            // second process: refused
        first!.Dispose();
        Assert.False(File.Exists(Path.Combine(_dir, BackupLock.FileName)));
        using (var again = BackupLock.TryAcquire(_dir)) Assert.NotNull(again);

        // a leftover file (the holder is gone, nobody keeps it open) older than the timeout does not block for ever
        var lockFile = Path.Combine(_dir, BackupLock.FileName);
        File.WriteAllText(lockFile, "pid 1");
        Assert.Null(BackupLock.TryAcquire(_dir));            // young leftover: still respected
        File.SetLastWriteTimeUtc(lockFile, DateTime.UtcNow.AddHours(-2));
        using var taken = BackupLock.TryAcquire(_dir);
        Assert.NotNull(taken);
    }
}
