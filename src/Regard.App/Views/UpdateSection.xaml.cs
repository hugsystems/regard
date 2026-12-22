using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Regard.App.Services;
using Regard.Updates;

namespace Regard.App.Views;

/// <summary>
/// Settings &gt; Updates: status, "Check for updates", download, "Restart and install", the switch for the daily check at start.
/// All logic is in <see cref="UpdateCoordinator"/> (Regard.Updates, tested there); this control only shows its state.
/// </summary>
public sealed partial class UpdateSection : UserControl
{
    private readonly UpdateService _service = UpdateService.Current;
    private bool _loading;

    public UpdateSection()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _service.Coordinator.Changed += OnChanged;
            Refresh();
        };
        Unloaded += (_, _) => _service.Coordinator.Changed -= OnChanged;
    }

    private void OnChanged() => UpdateService.OnUi(DispatcherQueue, Refresh);

    private void Refresh()
    {
        var c = _service.Coordinator;
        _loading = true;
        try
        {
            StatusText.Text = _service.StatusText();
            var busy = c.State is UpdateState.Checking or UpdateState.Downloading;
            CheckButton.IsEnabled = c.IsInstalled && !busy;
            DownloadButton.Visibility = c.State == UpdateState.Available ? Visibility.Visible : Visibility.Collapsed;
            RestartButton.Visibility = c.State == UpdateState.Ready ? Visibility.Visible : Visibility.Collapsed;
            DownloadBar.Visibility = c.State == UpdateState.Downloading ? Visibility.Visible : Visibility.Collapsed;
            DownloadBar.Value = c.Progress;
            var notes = _service.NotesText();
            NotesText.Text = notes;
            NotesExpander.Visibility = notes.Length > 0 && c.State is UpdateState.Available or UpdateState.Downloading or UpdateState.Ready ? Visibility.Visible : Visibility.Collapsed;
            AutoCheckToggle.IsEnabled = c.IsInstalled;
            AutoCheckToggle.IsOn = c.Preferences.AutoCheck;
            AutoInstallToggle.IsEnabled = c.IsInstalled;
            AutoInstallToggle.IsOn = c.Preferences.AutoInstall;
        }
        finally { _loading = false; }
    }

    private async void Check_Click(object sender, RoutedEventArgs e) => await _service.Coordinator.CheckAsync(manual: true);

    private async void Download_Click(object sender, RoutedEventArgs e) => await _service.Coordinator.DownloadAsync();

    // Installs the downloaded version and starts it; this process ends (Velopack replaces the "current" folder).
    private void Restart_Click(object sender, RoutedEventArgs e) => _service.Coordinator.ApplyAndRestart();

    private void AutoCheck_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _service.Coordinator.SetAutoCheck(AutoCheckToggle.IsOn);
    }

    private void AutoInstall_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _service.Coordinator.SetAutoInstall(AutoInstallToggle.IsOn);
    }
}
