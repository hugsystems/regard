using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Regard.App.Helpers;
using Regard.App.ViewModels;

namespace Regard.App.Views;

public sealed partial class SettingsPage : Page
{
    private string? _lastBackupFolder;
    private bool _syncing;   // controls are being set from the view model: their change events must not write back

    public SettingsViewModel ViewModel { get; } = App.GetService<SettingsViewModel>();
    public SettingsStatusViewModel StatusViewModel { get; } = App.GetService<SettingsStatusViewModel>();
    public SettingsLabelsViewModel LabelsViewModel { get; } = App.GetService<SettingsLabelsViewModel>();

    /// <summary>Red for a failed automatic backup, the normal text color otherwise.</summary>
    public static Microsoft.UI.Xaml.Media.Brush ResultBrush(bool isError) =>
        (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[isError ? "SystemFillColorCriticalBrush" : "TextFillColorSecondaryBrush"];

    public SettingsPage()
    {
        InitializeComponent();
        HolidayCombo.ItemsSource = SettingsViewModel.HolidayRegions;
        LanguageCombo.SelectedIndex = ViewModel.LanguageIndex;
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.MessageIsError))
                MessageBar.Severity = ViewModel.MessageIsError ? InfoBarSeverity.Error : InfoBarSeverity.Success;
            if (e.PropertyName is nameof(SettingsViewModel.AutoEnabled) or nameof(SettingsViewModel.AutoKeep) or nameof(SettingsViewModel.HolidayRegion))
                SyncControls();
        };
        StatusViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsStatusViewModel.MessageIsError))
                StatusBar.Severity = StatusViewModel.MessageIsError ? InfoBarSeverity.Error : InfoBarSeverity.Success;
        };
        LabelsViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsLabelsViewModel.MessageIsError))
                LabelsBar.Severity = LabelsViewModel.MessageIsError ? InfoBarSeverity.Error : InfoBarSeverity.Success;
        };
        Loaded += async (_, _) =>
        {
            await ViewModel.LoadAsync();
            SyncControls();
            await StatusViewModel.LoadAsync();
            await LabelsViewModel.LoadAsync();
            // --tab labels (screenshots, hidden option): scroll to the labels section.
            if (App.StartArgs.Tab == "labels") { await Task.Delay(800); LabelsSection.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0 }); }
            // --tab bottom (screenshots, hidden option): scroll to the end of the page (Updates, About).
            if (App.StartArgs.Tab == "bottom") { await Task.Delay(800); PageScroll.ChangeView(null, PageScroll.ScrollableHeight, null, true); }
        };
    }

    /// <summary>Puts the stored values into the toggle, the number box and the state picker.</summary>
    private void SyncControls()
    {
        _syncing = true;
        try
        {
            AutoToggle.IsOn = ViewModel.AutoEnabled;
            AutoKeepBox.Value = ViewModel.AutoKeep;
            HolidayCombo.SelectedItem = SettingsViewModel.HolidayRegions.FirstOrDefault(r => r.Code == ViewModel.HolidayRegion);
            LanguageCombo.SelectedIndex = ViewModel.LanguageIndex;
        }
        finally { _syncing = false; }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try { Pickers.Open(ViewModel.DataFolder); }
        catch (Exception ex) { ViewModel.Message = Regard.Core.UserMessages.Describe(ex); ViewModel.MessageIsError = true; }
    }

    // ------------------------------------------------------------------ language, about

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || LanguageCombo.SelectedIndex < 0 || LanguageCombo.SelectedIndex == ViewModel.LanguageIndex) return;
        ViewModel.LanguageIndex = LanguageCombo.SelectedIndex;
    }

    /// <summary>"Jetzt neu starten": starts Regard again (it waits for this instance to end) so that the new language applies.</summary>
    private void LanguageRestart_Click(object sender, RoutedEventArgs e) => AppRestart.RestartAndExit();

    private void AboutLicense_Click(object sender, RoutedEventArgs e) => OpenBundled(SettingsViewModel.LicenseFile);

    private void AboutNotices_Click(object sender, RoutedEventArgs e) => OpenBundled(SettingsViewModel.NoticesFile);

    /// <summary>Opens a text file that ships next to the program; without a program for its type the folder opens with the file selected.</summary>
    private void OpenBundled(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, name);
        try
        {
            if (!File.Exists(path)) throw new FileNotFoundException(null, name);
            try { Pickers.Open(path); }
            catch (System.ComponentModel.Win32Exception) { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\""); }
        }
        catch (Exception)
        {
            ViewModel.Message = L10n.Format("Settings.OpenFileFailed", name);
            ViewModel.MessageIsError = true;
        }
    }

    // ------------------------------------------------------------------ automatic backup

    private async void AutoToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncing || AutoToggle.IsOn == ViewModel.AutoEnabled) return;
        await ViewModel.SetAutoEnabledAsync(AutoToggle.IsOn);
    }

    private async void AutoKeep_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_syncing) return;
        if (double.IsNaN(sender.Value)) { SyncControls(); return; }   // the box was emptied: show the stored number again
        var keep = (int)Math.Round(sender.Value);
        if (keep == ViewModel.AutoKeep) return;
        await ViewModel.SetAutoKeepAsync(keep);
    }

    private async void AutoChange_Click(object sender, RoutedEventArgs e)
    {
        var folder = await Pickers.FolderAsync();
        if (folder is null) return;
        await ViewModel.SetAutoTargetAsync(folder);
    }

    private void AutoOpen_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(ViewModel.AutoTarget);   // not there before the first backup
            Pickers.Open(ViewModel.AutoTarget);
        }
        catch (Exception ex) { ViewModel.Message = Regard.Core.UserMessages.Describe(ex); ViewModel.MessageIsError = true; }
    }

    private async void HolidayCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || HolidayCombo.SelectedItem is not HolidayRegionItem item || item.Code == ViewModel.HolidayRegion) return;
        await ViewModel.SetHolidayRegionAsync(item.Code);
    }

    /// <summary>"Jetzt sichern": a backup right now into the automatic backup's folder, with the same rotation.</summary>
    private async void BackupNow_Click(object sender, RoutedEventArgs e)
    {
        OpenBackupFolder.Visibility = Visibility.Collapsed;
        if (await ViewModel.BackupNowAsync())
        {
            _lastBackupFolder = ViewModel.AutoTarget;
            OpenBackupFolder.Visibility = Ui.Show(_lastBackupFolder is not null);
        }
    }

    private async void BackupCreate_Click(object sender, RoutedEventArgs e)
    {
        OpenBackupFolder.Visibility = Visibility.Collapsed;
        var path = await Pickers.SaveAsync(Regard.Core.Backup.BackupRotation.FileName(DateTimeOffset.Now), L10n.Get("Settings.BackupFileType"), ".zip");
        if (path is null) return;
        if (await ViewModel.CreateBackupAsync(path))
        {
            _lastBackupFolder = Path.GetDirectoryName(path);
            OpenBackupFolder.Visibility = Ui.Show(_lastBackupFolder is not null);
        }
    }

    /// <summary>"Sicherung wiederherstellen…": any backup file; the dialog opens in the backup folder.</summary>
    private async void BackupRestore_Click(object sender, RoutedEventArgs e)
    {
        OpenBackupFolder.Visibility = Visibility.Collapsed;
        var path = await Pickers.OpenAsync(".zip", ViewModel.RestorePickerFolder);
        if (path is null) return;
        await ConfirmAndRestoreAsync(path, Path.GetFileName(path));
    }

    /// <summary>"Wiederherstellen…" in the row of an existing backup.</summary>
    private async void RestoreRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: BackupFileRow row } || !ViewModel.IsIdle) return;
        OpenBackupFolder.Visibility = Visibility.Collapsed;
        await ConfirmAndRestoreAsync(row.Path, row.DateText);
    }

    private async Task ConfirmAndRestoreAsync(string path, string description)
    {
        // Restoring replaces everything: ask first and say what happens (the current data stay as a copy for 30 days, Regard restarts).
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L10n.Format("Settings.RestoreConfirmTitle", description),
            Content = new TextBlock { Text = L10n.Format("Settings.RestoreConfirmText", ViewModel.DataFolder, path), TextWrapping = TextWrapping.Wrap, MaxWidth = 460 },
            PrimaryButtonText = L10n.Get("Settings.RestoreConfirmYes"),
            CloseButtonText = L10n.Get("Settings.RestoreConfirmNo"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;

        if (await ViewModel.RestoreBackupAsync(path))
        {
            // The data on disk changed under the running app: start it again (this instance ends).
            AppRestart.RestartAndExit();
        }
    }

    private void OpenBackupFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_lastBackupFolder is null) return;
        try { Pickers.Open(_lastBackupFolder); }
        catch (Exception ex) { ViewModel.Message = Regard.Core.UserMessages.Describe(ex); ViewModel.MessageIsError = true; }
    }

    // ------------------------------------------------------------------ Status verwalten

    private async void StatusAdd_Click(object sender, RoutedEventArgs e) => await StatusViewModel.AddAsync();

    private async void StatusSave_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: StatusEditRow row }) await StatusViewModel.SaveAsync(row);
    }

    private async void StatusDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: StatusEditRow row } || !row.CanDelete) return;
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L10n.Get("Status.DeleteConfirmTitle"),
            Content = new TextBlock { Text = L10n.Format("Status.DeleteConfirmText", row.Label, row.Code), TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
            PrimaryButtonText = L10n.Get("Status.DeleteConfirmYes"),
            CloseButtonText = L10n.Get("Status.DeleteConfirmNo"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await confirm.ShowAsync() == ContentDialogResult.Primary) await StatusViewModel.DeleteAsync(row);
    }
    // ------------------------------------------------------------------ Labels (kinds of phone numbers, email addresses and addresses)

    private async void LabelAdd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LabelGroup group }) await LabelsViewModel.AddAsync(group);
    }

    private async void LabelNew_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter || sender is not FrameworkElement { Tag: LabelGroup group }) return;
        e.Handled = true;
        if (group.HasNewName) await LabelsViewModel.AddAsync(group);
    }

    private async void LabelDefault_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LabelEditRow row } && !row.IsDefault) await LabelsViewModel.SetDefaultAsync(row);
    }

    /// <summary>The name is stored when the box loses focus or Enter is pressed; an unchanged name does nothing.</summary>
    private async void LabelName_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LabelEditRow { IsDirty: true } row }) await LabelsViewModel.SaveNameAsync(row);
    }

    private async void LabelName_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter || sender is not FrameworkElement { Tag: LabelEditRow { IsDirty: true } row }) return;
        e.Handled = true;
        await LabelsViewModel.SaveNameAsync(row);
    }

    private async void LabelUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LabelEditRow row }) await LabelsViewModel.MoveAsync(row, -1);
    }

    private async void LabelDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LabelEditRow row }) await LabelsViewModel.MoveAsync(row, +1);
    }

    private async void LabelHide_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LabelEditRow row }) await LabelsViewModel.SetHiddenAsync(row, !row.Hidden);
    }

    private async void LabelDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: LabelEditRow row } || !row.CanDelete) return;
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = L10n.Get("Labels.DeleteConfirmTitle"),
            Content = new TextBlock { Text = L10n.Format("Labels.DeleteConfirmText", row.Name), TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
            PrimaryButtonText = L10n.Get("Labels.DeleteConfirmYes"),
            CloseButtonText = L10n.Get("Labels.DeleteConfirmNo"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await confirm.ShowAsync() == ContentDialogResult.Primary) await LabelsViewModel.DeleteAsync(row);
    }
}
