namespace Regard.Core.Backup;

/// <summary>
/// A lock file <c>&lt;target&gt;\.regard-backup.lock</c> that keeps two processes (the app and <c>backup auto run</c>, or two scheduled tasks)
/// from backing up into the same folder at the same time. The file is held open exclusively and deleted when the lock is released
/// (also when the process dies); a leftover file older than <see cref="StaleAfter"/> (a share that dropped, a killed machine) is taken over.
/// </summary>
public sealed class BackupLock : IDisposable
{
    public const string FileName = ".regard-backup.lock";
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(30);

    private FileStream? _stream;

    private BackupLock(FileStream stream) => _stream = stream;

    /// <summary>Takes the lock for <paramref name="folder"/> (which must exist). Null when another process holds it.</summary>
    public static BackupLock? TryAcquire(string folder, TimeSpan? staleAfter = null)
    {
        var path = Path.Combine(folder, FileName);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
                try
                {
                    var text = System.Text.Encoding.UTF8.GetBytes($"pid {Environment.ProcessId} {DateTime.UtcNow:o}\n");
                    fs.Write(text, 0, text.Length);
                    fs.Flush();
                }
                catch { fs.Dispose(); throw; }
                return new BackupLock(fs);
            }
            catch (IOException) when (File.Exists(path))
            {
                // held by someone, or left behind: only an old, unheld file may be taken over
                if (File.GetLastWriteTimeUtc(path) > DateTime.UtcNow - (staleAfter ?? StaleAfter)) return null;
                try { File.Delete(path); }
                catch (IOException) { return null; }
                catch (UnauthorizedAccessException) { return null; }
            }
        }
        return null;
    }

    public void Dispose()
    {
        _stream?.Dispose();   // DeleteOnClose removes the file
        _stream = null;
    }
}
