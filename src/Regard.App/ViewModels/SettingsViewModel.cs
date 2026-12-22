using System.Collections.ObjectModel;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core;
using Regard.Core.Backup;
using Regard.Core.Services;
using Regard.Localization;

namespace Regard.App.ViewModels;

/// <summary>One entry of the holiday state picker.</summary>
public sealed record HolidayRegionItem(string Code, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// Settings page: data folder, the automatic backup (on by default: toggle, target folder, number to keep, last result, "Jetzt sichern"),
/// manual backup and restore (B1) and the holiday state of the calendar. Everything goes through <see cref="AutoBackupService"/>,
/// <see cref="BackupService"/> and <see cref="HolidayService"/>.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly DataLocation _location;
    private readonly BackupService _backup;
    private readonly AutoBackupService _auto;
    private readonly HolidayService _holidays;
    private readonly TimeProvider _time;
    private readonly UiPrefs? _prefs;
    private readonly bool _startedGerman;

    public SettingsViewModel(DataLocation location, BackupService backup, AutoBackupService auto, HolidayService holidays,
        string? version = null, TimeProvider? time = null, UiPrefs? prefs = null)
    {
        _prefs = prefs;
        _startedGerman = L10n.IsGerman;
        _languageIndex = LanguageIndexOf(prefs?.Language);
        _location = location;
        _backup = backup;
        _auto = auto;
        _holidays = holidays;
        _time = time ?? TimeProvider.System;
        VersionText = L10n.Format("Settings.Version", version ?? CurrentVersion());
        _autoTarget = auto.DefaultTarget;
    }

    /// <summary>Raised when the automatic backup settings or its last result changed (the info bars of the main window re-read them).</summary>
    public event Action? AutoBackupChanged;

    public static IReadOnlyList<HolidayRegionItem> HolidayRegions { get; } =
        HolidayService.Regions.Select(r => new HolidayRegionItem(r.Code, r.Name)).ToList();

    // ---------------------------------------------------------------- language

    /// <summary>The settings behind the three entries of the language picker: follow Windows, English, German.</summary>
    public static IReadOnlyList<string> LanguageSettings { get; } = [UiLanguage.System, UiLanguage.English, UiLanguage.German];

    public static int LanguageIndexOf(string? setting) => Math.Max(0, LanguageSettings.ToList().IndexOf(UiLanguage.Normalize(setting)));

    /// <summary>Index into <see cref="LanguageSettings"/>; changing it is saved at once and takes effect at the next start.</summary>
    [ObservableProperty] private int _languageIndex;

    partial void OnLanguageIndexChanged(int value)
    {
        if (value < 0 || value >= LanguageSettings.Count) return;
        _prefs?.SetLanguage(LanguageSettings[value]);
        OnPropertyChanged(nameof(RestartRequired));
    }

    /// <summary>True when the chosen language is not the one this run started with: the page offers "Jetzt neu starten".</summary>
    public bool RestartRequired =>
        _prefs is not null && UiLanguage.IsGerman(UiLanguage.Resolve(LanguageSettings[Math.Clamp(LanguageIndex, 0, LanguageSettings.Count - 1)])) != _startedGerman;

    // ---------------------------------------------------------------- about

    public const string RepositoryUrl = "https://github.com/hugsystems/regard";
    public const string LicenseFile = "LICENSE";
    public const string NoticesFile = "THIRD-PARTY-NOTICES.md";

    // ---------------------------------------------------------------- automatic backup

    [ObservableProperty] private bool _autoEnabled = true;
    [ObservableProperty] private string _autoTarget;
    [ObservableProperty] private int _autoKeep = AutoBackupService.DefaultKeep;
    [ObservableProperty] private string _lastBackupText = L10n.Get("Settings.NoBackupYet");
    [ObservableProperty] private string _lastResultText = "";
    [ObservableProperty] private bool _lastResultIsError;
    [ObservableProperty] private string _holidayRegion = HolidayService.DefaultRegion;

    /// <summary>The backups found in the target folder, newest first, each with "Wiederherstellen…".</summary>
    public ObservableCollection<BackupFileRow> Backups { get; } = new();

    /// <summary>Warnings about the target folder (same disk, cloud sync), shown under the target.</summary>
    public ObservableCollection<string> TargetWarnings { get; } = new();

    public bool HasBackups => Backups.Count > 0;
    public bool NoBackups => Backups.Count == 0;
    public bool HasTargetWarnings => TargetWarnings.Count > 0;

    /// <summary>Folder the "other file" picker starts in: the backup folder when it exists.</summary>
    public string? RestorePickerFolder => Directory.Exists(AutoTarget) ? AutoTarget : null;

    /// <summary>
    /// Lists the backups of the target folder (newest first) and asks Core's target check for warnings (same disk as the data, synchronized cloud folder);
    /// called after every change of the target and after every backup. Never throws: an unreachable folder lists nothing.
    /// </summary>
    public async Task ReloadBackupsAsync()
    {
        var now = _time.GetLocalNow();
        var rows = new List<BackupFileRow>();
        var warnings = new List<string>();
        try
        {
            rows.AddRange((await _auto.ListBackupsAsync()).Select(f => BackupFileRow.From(f, now)));
            warnings.AddRange((await _auto.CheckTargetAsync(AutoTarget)).Warnings.Select(w => w.Message));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { /* the list and the advice are never an error */ }

        Backups.Clear();
        foreach (var row in rows) Backups.Add(row);
        TargetWarnings.Clear();
        foreach (var w in warnings) TargetWarnings.Add(w);
        OnPropertyChanged(nameof(HasBackups));
        OnPropertyChanged(nameof(NoBackups));
        OnPropertyChanged(nameof(HasTargetWarnings));
        OnPropertyChanged(nameof(RestorePickerFolder));
    }

    public bool HasLastResult => LastResultText.Length > 0;
    partial void OnLastResultTextChanged(string value) => OnPropertyChanged(nameof(HasLastResult));

    public static string DaysAgo(int days) => days switch
    {
        0 => L10n.Get("Settings.Today"),
        1 => L10n.Get("Settings.Yesterday"),
        _ => L10n.Format("Settings.DaysAgo", days),
    };

    /// <summary>Reads the stored settings into the properties (no change is written).</summary>
    public async Task LoadAsync()
    {
        var s = await _auto.GetSettingsAsync();
        AutoEnabled = s.Enabled;
        AutoTarget = s.Target;
        AutoKeep = s.Keep;
        HolidayRegion = await _holidays.GetRegionAsync();
        ShowResult(s);
        await ReloadBackupsAsync();
    }

    private void ShowResult(AutoBackupSettings s)
    {
        var now = _time.GetLocalNow();
        if (s.LastRunUtc is { } at)
        {
            var local = at.ToLocalTime();
            var days = Math.Max(0, (int)Math.Floor((now - local).TotalDays));
            LastBackupText = L10n.Format("Settings.LastBackup", local.ToString("d", L10n.Culture) + " " + local.ToString("t", L10n.Culture), DaysAgo(days));
        }
        else LastBackupText = L10n.Get("Settings.NoBackupYet");

        LastResultIsError = s.LastResultOk == false;
        LastResultText = s.LastResultOk switch
        {
            true => L10n.Format("Settings.AutoResultOk", s.LastResultMessage ?? ""),
            false => L10n.Format("Settings.AutoResultError", s.LastResultMessage ?? ""),
            _ => "",
        };
    }

    private async Task<bool> UpdateAutoAsync(bool? enabled = null, string? target = null, int? keep = null)
    {
        try
        {
            var s = await _auto.UpdateAsync(enabled, target, keep);
            AutoEnabled = s.Enabled;
            AutoTarget = s.Target;
            AutoKeep = s.Keep;
            ShowResult(s);
            Message = null;
            await ReloadBackupsAsync();
            AutoBackupChanged?.Invoke();
            return true;
        }
        catch (RegardValidationException ex)
        {
            Message = Regard.Core.UserMessages.Describe(ex);
            MessageIsError = true;
            await LoadAsync();   // show what is really stored
            return false;
        }
    }

    public Task<bool> SetAutoEnabledAsync(bool enabled) => UpdateAutoAsync(enabled: enabled);

    public Task<bool> SetAutoTargetAsync(string folder) => UpdateAutoAsync(target: folder);

    public Task<bool> SetAutoKeepAsync(int keep) => UpdateAutoAsync(keep: keep);

    /// <summary>"Jetzt sichern": a backup right now into the automatic backup's folder, with the same rotation.</summary>
    public async Task<bool> BackupNowAsync()
    {
        Busy = true;
        try
        {
            var run = await _auto.RunNowAsync();
            ShowResult(await _auto.GetSettingsAsync());
            await ReloadBackupsAsync();
            AutoBackupChanged?.Invoke();
            if (run.Ok)
            {
                Message = L10n.Format("Settings.BackupCreated", run.Path ?? "");
                MessageIsError = false;
                LastBackupFile = run.Path;
                return true;
            }
            Message = L10n.Format("Settings.BackupFailed", run.Message ?? "");
            MessageIsError = true;
            return false;
        }
        finally { Busy = false; }
    }

    /// <summary>The file of the backup that "Jetzt sichern" just made (null otherwise).</summary>
    [ObservableProperty] private string? _lastBackupFile;

    public async Task SetHolidayRegionAsync(string code)
    {
        await _holidays.SetRegionAsync(code);
        HolidayRegion = await _holidays.GetRegionAsync();   // the calendar reads the state again each time it is shown
    }

    // ---------------------------------------------------------------- data folder, manual backup

    public string DataFolder => _location.DataDir;
    public bool IsDemo => _location.IsDemo;
    public string VersionText { get; }

    [ObservableProperty] private string? _message;
    [ObservableProperty] private bool _messageIsError;
    [ObservableProperty] private bool _busy;

    public bool IsIdle => !Busy;
    partial void OnBusyChanged(bool value) => OnPropertyChanged(nameof(IsIdle));

    public bool HasMessage => Message is not null;
    partial void OnMessageChanged(string? value) => OnPropertyChanged(nameof(HasMessage));

    public async Task<bool> CreateBackupAsync(string zipPath)
    {
        Busy = true;
        try
        {
            await _backup.CreateAsync(zipPath);
            Message = L10n.Format("Settings.BackupCreated", zipPath);
            MessageIsError = false;
            return true;
        }
        catch (Exception ex)
        {
            Message = L10n.Format("Settings.BackupFailed", Regard.Core.UserMessages.Describe(ex));
            MessageIsError = true;
            return false;
        }
        finally { Busy = false; }
    }

    /// <summary>
    /// Replaces the data of the current data folder by the backup (the caller asked the user first and restarts the app afterwards).
    /// Returns true on success; the zip is checked before anything is touched.
    /// </summary>
    public async Task<bool> RestoreBackupAsync(string zipPath)
    {
        Busy = true;
        try
        {
            await BackupService.RestoreAsync(zipPath, _location.DataDir, overwrite: true);
            Message = L10n.Get("Settings.RestoreDone");
            MessageIsError = false;
            return true;
        }
        catch (Exception ex)
        {
            Message = L10n.Format("Settings.RestoreFailed", Regard.Core.UserMessages.Describe(ex));
            MessageIsError = true;
            return false;
        }
        finally { Busy = false; }
    }

    private static string CurrentVersion()
    {
        var info = typeof(SettingsViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        // "0.1.0+abcdef" -> "0.1.0"
        return info is null ? "0.1.0" : info.Split('+')[0];
    }
}
