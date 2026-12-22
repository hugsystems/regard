using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Regard.App.Helpers;
using Regard.App.Services;
using Regard.App.ViewModels;
using Regard.App.Views;
using WinUIEx;

namespace Regard.App;

public sealed partial class MainWindow : WindowEx
{
    static MainWindow()
    {
        // Window position and size of an unpackaged app: WinUIEx needs a storage that survives restarts. Set before the first window.
        WindowManager.PersistenceStorage = new JsonFileDictionary(Path.Combine(App.DataDir.DataDir, "window.json"));
    }

    public MainWindow()
    {
        InitializeComponent();
        SystemBackdrop = new MicaBackdrop();            // Mica; follows system light/dark
        ExtendsContentIntoTitleBar = true;
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "regard.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);   // window and taskbar icon
        SetTitleBar(TitleBarGrid);
        Title = App.StartArgs.Demo ? L10n.Get("Main.TitleDemo") : "Regard";
        DemoBadge.Visibility = Ui.Show(App.StartArgs.Demo);
        SizeChanged += (_, _) => UpdateRightInset();
    }

    public void ShowAndActivate()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
        this.SetForegroundWindow();
    }

    private void UpdateRightInset()
    {
        // Keep the title bar content clear of the caption buttons.
        if (Content?.XamlRoot is { } root)
            RightInsetColumn.Width = new GridLength(AppWindow.TitleBar.RightInset / root.RasterizationScale + 8);
    }

    private void Nav_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateRightInset();
        RefreshBackupNotice();
        if (Nav.SettingsItem is NavigationViewItem settings) settings.Content = L10n.Get("Nav.Settings");
        Nav.DisplayModeChanged += (_, _) => UpdateNavTooltips();
        UpdateNavTooltips();
        // The keyboard focus frame of the navigation stays (keyboard users need it); the pages take the focus into their work area at start.
        Nav.SelectedItem = App.StartArgs.Page switch
        {
            "calendar" => Nav.MenuItems[1],
            "tasks" => Nav.MenuItems[2],
            "quality" => Nav.MenuItems[3],
            "settings" => Nav.SettingsItem,
            _ => Nav.MenuItems[0],
        };
        if (App.StartArgs.Capture is { Length: > 0 } file) _ = CaptureAndExitAsync(file);
    }

    /// <summary>In the compact navigation (icons only) every item gets a tooltip with its name; with labels the tooltip would only repeat them.</summary>
    private void UpdateNavTooltips()
    {
        var compact = Nav.DisplayMode == NavigationViewDisplayMode.Compact;
        var items = Nav.MenuItems.OfType<NavigationViewItem>().ToList();
        if (Nav.SettingsItem is NavigationViewItem settings) items.Add(settings);
        foreach (var item in items) ToolTipService.SetToolTip(item, compact ? item.Content as string : null);
    }

    // ------------------------------------------------------------------ info bars: first start, backup reminder

    public AppNoticesViewModel Notices { get; } = App.GetService<AppNoticesViewModel>();

    private void FirstStartClose_Click(object sender, RoutedEventArgs e) => Notices.DismissFirstStart();

    private void NoticeOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try { Pickers.Open(Notices.DataFolder); }
        catch (Exception ex) { App.LogCrash("Open folder: " + ex); }
    }

    /// <summary>"Einstellungen" on the backup problem bar: the settings page shows the target, the last result and "Jetzt sichern".</summary>
    private void NoticeOpenSettings_Click(object sender, RoutedEventArgs e) => Nav.SelectedItem = Nav.SettingsItem;

    /// <summary>Re-reads the automatic backup state (after a run, after a change in the settings) and shows or hides the problem bar.</summary>
    public async void RefreshBackupNotice()
    {
        try { await Notices.RefreshAsync(); }
        catch (Exception ex) { App.LogCrash("Backup notice: " + ex); }
    }

    /// <summary>--capture file.png [--capture-delay seconds]: save a picture of the window to a PNG after loading, then exit (see WindowCapture).</summary>
    private async Task CaptureAndExitAsync(string file)
    {
        try
        {
            // 1360 x 840 device-independent pixels by default, or --size WxH (AppWindow.Resize takes physical pixels): same layout on every display scale.
            var dpiScale = Content.XamlRoot?.RasterizationScale ?? 1.0;
            var width = App.StartArgs.Width ?? 1360;
            var height = App.StartArgs.Height ?? 840;
            AppWindow.Resize(new Windows.Graphics.SizeInt32((int)Math.Round(width * dpiScale), (int)Math.Round(height * dpiScale)));
            await Task.Delay(TimeSpan.FromSeconds(App.StartArgs.CaptureDelay));
            // The real window first (title bar, caption buttons); a blank answer (no desktop attached) falls back to rendering the XAML content.
            this.SetForegroundWindow();
            await Task.Delay(500);
            if (!await WindowCapture.SaveWindowAsync(this.GetWindowHandle(), dpiScale, file))
                await WindowCapture.SaveAsync((FrameworkElement)Content, file);
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(file + ".error.txt", ex.ToString()); } catch { /* nothing more to do */ }
        }
        Application.Current.Exit();
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var page = args.IsSettingsSelected
            ? typeof(SettingsPage)
            : (args.SelectedItemContainer?.Tag as string) switch
            {
                "calendar" => typeof(CalendarPage),
                "tasks" => typeof(TasksPage),
                "quality" => typeof(QualityPage),
                _ => typeof(ContactsPage),
            };
        Notices.OnContactsPage = page == typeof(ContactsPage);
        if (ContentFrame.CurrentSourcePageType != page) ContentFrame.Navigate(page, page == typeof(ContactsPage) ? TakePendingContact() : null);
    }

    private long? _pendingContactId;

    private object? TakePendingContact()
    {
        var id = _pendingContactId;
        _pendingContactId = null;
        return id;
    }

    /// <summary>Shows the contacts page with this contact selected ("Zum Kontakt wechseln"). ContactsPage reads the <c>long</c> navigation parameter.</summary>
    public void NavigateToContact(long contactId)
    {
        var contacts = Nav.MenuItems[0];
        if (ReferenceEquals(Nav.SelectedItem, contacts))
        {
            ContentFrame.Navigate(typeof(ContactsPage), contactId);
            return;
        }
        _pendingContactId = contactId;
        Nav.SelectedItem = contacts;
    }
}
