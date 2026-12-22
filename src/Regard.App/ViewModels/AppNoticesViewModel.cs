using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core.Backup;

namespace Regard.App.ViewModels;

/// <summary>
/// The notices above the pages: the one-line welcome (contacts page only, first start only: where the data lives, that the backup runs by itself)
/// and the backup problem bar.
/// The automatic backup never asks anything; the second bar shows <b>only</b> when the last automatic backup failed or the last successful one is
/// older than three days while the feature is on (rules: <see cref="AutoBackupService.NeedsAttention"/>).
/// </summary>
public sealed partial class AppNoticesViewModel : ObservableObject
{
    private readonly UiPrefs _prefs;
    private readonly AutoBackupService? _auto;
    private readonly TimeProvider _time;
    private readonly string _dataFolder;

    public AppNoticesViewModel(UiPrefs prefs, string dataFolder, AutoBackupService? auto = null, TimeProvider? time = null)
    {
        _prefs = prefs;
        _dataFolder = dataFolder;
        _auto = auto;
        _time = time ?? TimeProvider.System;
        _prefs.EnsureFirstSeen(_time.GetLocalNow());
        _prefs.Changed += RefreshFirstStart;
        RefreshFirstStart();
    }

    [ObservableProperty] private bool _showFirstStart;
    [ObservableProperty] private bool _onContactsPage = true;
    [ObservableProperty] private bool _showBackupProblem;
    [ObservableProperty] private string _firstStartMessage = "";
    [ObservableProperty] private string _firstStartTooltip = "";
    [ObservableProperty] private string _backupProblemMessage = "";

    public string DataFolder => _dataFolder;

    /// <summary>The welcome line shows only on the contacts page and only until it was closed once.</summary>
    public bool ShowFirstStartBar => ShowFirstStart && OnContactsPage;

    partial void OnShowFirstStartChanged(bool value) => OnPropertyChanged(nameof(ShowFirstStartBar));
    partial void OnOnContactsPageChanged(bool value) => OnPropertyChanged(nameof(ShowFirstStartBar));

    private void RefreshFirstStart()
    {
        ShowFirstStart = !_prefs.FirstStartDismissed;
        FirstStartMessage = L10n.Get("Notice.FirstStart");   // no long path in the line itself; it is the tooltip of "Datenordner"
        FirstStartTooltip = L10n.Format("Notice.FirstStartFolderTip", _dataFolder);
    }

    /// <summary>Reads the backup state and shows or hides the problem bar. Called at start, after every automatic run and when the settings change.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        RefreshFirstStart();
        if (_auto is null) { ShowBackupProblem = false; return; }
        var s = await _auto.GetSettingsAsync(ct);
        var now = _time.GetUtcNow();
        if (!AutoBackupService.NeedsAttention(s, now)) { ShowBackupProblem = false; return; }
        BackupProblemMessage = s.LastResultOk == false
            ? L10n.Format("Notice.BackupFailed", s.LastResultMessage ?? "")
            : L10n.Format("Notice.BackupOld", Math.Max(1, (int)Math.Floor((now - s.LastRunUtc!.Value).TotalDays)));
        ShowBackupProblem = true;
    }

    public void DismissFirstStart() => _prefs.DismissFirstStart();
}
