using Regard.Core.Backup;

namespace Regard.App.Services;

/// <summary>
/// Drives the automatic backup while the app runs: the first check about a minute after the start, then every hour, and once more at a clean
/// shutdown (bounded, no dialog). Each check is <see cref="AutoBackupService.RunIfDueAsync"/>, which only backs up when one is due and never throws.
/// UI-free: the timings are parameters so that the tests do not wait.
/// </summary>
public sealed class AutoBackupScheduler : IDisposable
{
    public static readonly TimeSpan DefaultFirstDelay = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromHours(1);
    public static readonly TimeSpan DefaultShutdownLimit = TimeSpan.FromSeconds(5);

    private readonly AutoBackupService _service;
    private readonly TimeSpan _firstDelay;
    private readonly TimeSpan _interval;
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    public AutoBackupScheduler(AutoBackupService service, TimeSpan? firstDelay = null, TimeSpan? interval = null)
    {
        _service = service;
        _firstDelay = firstDelay ?? DefaultFirstDelay;
        _interval = interval ?? DefaultInterval;
    }

    /// <summary>After every check (also when nothing was due); raised on a thread-pool thread.</summary>
    public event Action<AutoBackupRun>? Checked;

    public void Start()
    {
        if (_loop != null) return;
        _loop = Task.Run(LoopAsync);
    }

    private async Task LoopAsync()
    {
        try
        {
            await Task.Delay(_firstDelay, _stop.Token);
            while (!_stop.IsCancellationRequested)
            {
                var run = await _service.RunIfDueAsync(_stop.Token);
                try { Checked?.Invoke(run); } catch (Exception) { /* a listener must not end the loop */ }
                await Task.Delay(_interval, _stop.Token);
            }
        }
        catch (OperationCanceledException) { /* stopped */ }
    }

    /// <summary>
    /// Clean shutdown: stops the timer and makes a backup if one is due, waiting at most <paramref name="limit"/> (default 5 seconds).
    /// A backup that does not finish in time is cancelled and leaves no half-written file.
    /// </summary>
    public async Task<AutoBackupRun> RunAtShutdownAsync(TimeSpan? limit = null)
    {
        _stop.Cancel();
        using var cts = new CancellationTokenSource(limit ?? DefaultShutdownLimit);
        var run = await _service.RunIfDueAsync(cts.Token);
        try { Checked?.Invoke(run); } catch (Exception) { }
        return run;
    }

    public void Dispose() => _stop.Cancel();
}
