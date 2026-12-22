using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Regard.App.Helpers;
using Regard.App.ViewModels;

namespace Regard.App.Views;

/// <summary>
/// Calendar (day, week, month). Everything that can be clicked is a real <see cref="Button"/>: appointment chips, day numbers and "+n weitere".
/// So the keyboard reaches them (Tab, arrow keys between neighbours, Enter opens) and a screen reader reads their
/// <c>AutomationProperties.Name</c> ("10:00–11:00, Besprechung, Angebot, Firma X, überfällig"). Overdue shows an icon and the word, not only a color.
/// </summary>
public sealed partial class CalendarPage : Page
{
    private const double HourHeight = 60;      // a 30/40-minute item is at least TimeGridLayout.MinHeightMinutes (40) high: room for a two-line title
    private const double GutterWidth = 72;
    private const int MonthMaxItems = 2;       // two-line chips: header + two chips + "+n weitere" fit a month row
    private const double DayBoxSize = 24;
    private const double TallChipMinHeight = 52;   // below this a timed chip shows a small start time and the (wrapping) title side by side

    private enum ChipKind { Month, Banner, Timed }

    private bool _initialized;
    private bool _syncingMode;
    private string? _scrollKey;      // which view the time grid scrolled for last (mode + first day)
    private double _scrollOffset;    // its vertical offset: kept when the same view is rebuilt after a change
    private DateTime? _focusDate;   // the day of the chip or day number that has the keyboard focus ("N" creates an appointment there)

    public CalendarViewModel ViewModel { get; } = App.GetService<CalendarViewModel>();

    public CalendarPage()
    {
        InitializeComponent();
        LegendHost.Content = BuildLegend();
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CalendarViewModel.Days)) RebuildBody();
            else if (e.PropertyName == nameof(CalendarViewModel.Mode)) SyncModeBar();
        };
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ActivityChanges.Changed += OnActivitiesChanged;
        if (!_initialized)
        {
            _initialized = true;
            // Screenshot aid: REGARD_CALENDAR_MODE=day|week|month selects the first view (used with --page calendar --capture).
            if (Enum.TryParse<CalendarViewMode>(Environment.GetEnvironmentVariable("REGARD_CALENDAR_MODE"), true, out var startMode))
                ViewModel.Mode = startMode;
            SyncModeBar();
            await ViewModel.InitializeAsync();
        }
        else await ViewModel.ReloadAsync();   // changed elsewhere (contact tabs, task list) while this page was cached
        RebuildBody();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ActivityChanges.Changed -= OnActivitiesChanged;
        base.OnNavigatedFrom(e);
    }

    private void OnActivitiesChanged() => DispatcherQueue.TryEnqueue(async () => await ViewModel.ReloadAsync());

    private async void Today_Click(object sender, RoutedEventArgs e) => await ViewModel.ShowTodayAsync();
    private async void Prev_Click(object sender, RoutedEventArgs e) => await ViewModel.PreviousAsync();
    private async void Next_Click(object sender, RoutedEventArgs e) => await ViewModel.NextAsync();

    private async void New_Click(object sender, RoutedEventArgs e) => await NewAtAsync(DefaultNewStart(), false);

    private async void New_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await NewAtAsync(DefaultNewStart(), false);
    }

    /// <summary>"N": a new appointment on the day that has the keyboard focus (09:00), else like the button.</summary>
    private async void NewOnFocusedDay_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        var start = _focusDate is { } day ? day.Date.AddHours(9) : DefaultNewStart();
        await NewAtAsync(start, false);
    }

    /// <summary>The shown day (or today when another day is shown) at 09:00.</summary>
    private DateTime DefaultNewStart() =>
        (ViewModel.Mode == CalendarViewMode.Day ? ViewModel.Anchor.Date : DateTime.Today).AddHours(9);

    private async void ModeBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_syncingMode) return;
        if (sender.SelectedItem?.Tag is string tag && Enum.TryParse<CalendarViewMode>(tag, out var mode) && mode != ViewModel.Mode)
            await ViewModel.SetModeAsync(mode);
    }

    private void SyncModeBar()
    {
        _syncingMode = true;
        try
        {
            var tag = ViewModel.Mode.ToString();
            ModeBar.SelectedItem = ModeBar.Items.FirstOrDefault(i => i.Tag as string == tag);
        }
        finally { _syncingMode = false; }
    }

    private Task<bool> NewAtAsync(DateTime start, bool allDay) => ActivityDialogs.NewAsync(XamlRoot, start, allDay);

    // ---------------------------------------------------------------- building

    private void RebuildBody()
    {
        var days = ViewModel.Days;
        if (days.Count == 0) { Body.Child = null; return; }
        var content = ViewModel.Mode == CalendarViewMode.Month ? BuildMonth(days) : BuildTimeGrid(days);
        // Arrow keys move the focus between neighbouring chips and day numbers.
        content.XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled;
        Body.Child = content;
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    /// <summary>Weekends and public holidays: a visible light gray (the "subtle" fill was hardly to be seen), same in the legend.</summary>
    private static Brush OffDayBrush => Res("SolidBackgroundFillColorSecondaryBrush");

    private Border Cell(UIElement child, Thickness? border = null) =>
        new() { Style = (Style)Resources["CalendarCellStyle"], BorderThickness = border ?? new Thickness(0, 0, 1, 1), Child = child };

    /// <summary>Tooltip: time (or "Ganztägig"), subject, contact, location, result; "überfällig" for past open items.</summary>
    private static string ChipTip(ActivityRow row, bool overdue)
    {
        var lines = new List<string> { row.DateTimeText + (row.End is { } e && !row.AllDay && e > row.Start ? "–" + e.ToString("t", L10n.Culture) : ""), row.Subject };
        if (row.ContactText.Length > 0) lines.Add(row.ContactText);
        if (row.Location.Length > 0) lines.Add(row.Location);
        if (row.HasResult) lines.Add(row.Result);
        if (overdue) lines.Add(L10n.Get("Ui.Overdue"));
        return string.Join("\n", lines);
    }

    /// <summary>Chip text: "Ganztägig" or the start time in front of the subject.</summary>
    private static string ChipText(ActivityRow row) =>
        (row.AllDay ? L10n.Get("Ui.AllDay") : row.Start.ToString("t", L10n.Culture)) + "  " + row.Subject;

    private static FontIcon Icon(string glyph, Brush foreground, double size = 12) =>
        new() { Glyph = glyph, FontSize = size, Foreground = foreground, VerticalAlignment = VerticalAlignment.Center };

    private static TextBlock Label(string text, double size, Brush foreground, int maxLines, bool done = false, Windows.UI.Text.FontWeight? weight = null) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight ?? FontWeights.Normal,
        Foreground = foreground,
        TextTrimming = TextTrimming.CharacterEllipsis,
        // whole words only: a long word is cut with an ellipsis (the tooltip has the full text), never broken in the middle without a hyphen
        TextWrapping = maxLines > 1 ? TextWrapping.WrapWholeWords : TextWrapping.NoWrap,
        MaxLines = maxLines,
        // Done: strikethrough in the secondary text color, so it stays readable.
        TextDecorations = done ? Windows.UI.Text.TextDecorations.Strikethrough : Windows.UI.Text.TextDecorations.None,
    };

    /// <summary>
    /// One appointment as a button: colored bar (type color, red and thicker when overdue), type icon, warning icon plus the word "überfällig"
    /// for open items in the past. Click or Enter edits, the context menu offers the rest.
    /// </summary>
    private Button MakeChip(ActivityRow row, ChipKind kind, double height = 0)
    {
        var now = DateTime.Now;
        var overdue = row.IsOverdueAt(now);
        var primary = row.IsDone ? Res("TextFillColorSecondaryBrush") : Res("TextFillColorPrimaryBrush");
        var secondary = Res("TextFillColorSecondaryBrush");
        var critical = Res("SystemFillColorCriticalBrush");

        var bar = new Border
        {
            Width = overdue ? 4 : 3,
            Background = new SolidColorBrush(Ui.ParseColor(overdue ? "#D32F2F" : row.Color)),
            CornerRadius = new CornerRadius(2, 0, 0, 2),
        };
        var body = new Grid { Padding = new Thickness(5, 1, 4, 1), ColumnSpacing = 4 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        // Short timed chips keep every pixel for the title: the type is in the tooltip and the screen reader name.
        var shortTimed = kind == ChipKind.Timed && height < TallChipMinHeight;
        if (!shortTimed) icons.Children.Add(Icon(row.Glyph, secondary, 11));
        if (overdue) icons.Children.Add(Icon("", critical, 11));   // warning triangle: overdue (also in the name and the tooltip)
        Grid.SetColumn(icons, 0);
        body.Children.Add(icons);

        UIElement text;
        if (kind != ChipKind.Timed)
        {
            text = Label(ChipText(row), 13, primary, kind == ChipKind.Month ? 2 : 1, row.IsDone);
        }
        else if (height >= TallChipMinHeight)
        {
            // time on its own line (small), the subject below it with room for more lines
            var lines = Math.Max(1, (int)((height - 20) / 17));
            var stack = new StackPanel();
            var time = row.Start.ToString("t", L10n.Culture)
                + (row.End is { } end && end > row.Start ? "–" + end.ToString("t", L10n.Culture) : "");
            stack.Children.Add(Label(time, 12, overdue ? critical : secondary, 1, weight: overdue ? FontWeights.SemiBold : null));
            // the word "überfällig" (next to the warning icon) on its own line when the chip is high enough
            if (overdue && height >= 62) stack.Children.Add(Label(L10n.Get("Ui.Overdue"), 12, critical, 1, weight: FontWeights.SemiBold));
            stack.Children.Add(Label(row.Subject, 13, primary, lines, row.IsDone));
            if (row.ContactText.Length > 0 && height >= 78) stack.Children.Add(Label(row.ContactText, 12, secondary, 1));
            text = stack;
        }
        else
        {
            // short appointment (up to ~40 minutes): the start time in small type on the left, the title next to it using the whole chip width
            // and wrapping to a second line before any ellipsis; the tooltip has the full text
            var row1 = new Grid { ColumnSpacing = 5, VerticalAlignment = VerticalAlignment.Center };
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var time = Label(row.Start.ToString("t", L10n.Culture), 12, overdue ? critical : secondary, 1);
            time.Margin = new Thickness(0, 2, 0, 0);
            Grid.SetColumn(time, 0);
            var subject = Label(row.Subject, 13, primary, 2, row.IsDone);
            Grid.SetColumn(subject, 1);
            row1.Children.Add(time);
            row1.Children.Add(subject);
            text = row1;
        }
        Grid.SetColumn((FrameworkElement)text, 1);
        body.Children.Add(text);

        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.Children.Add(bar);
        Grid.SetColumn(body, 1);
        content.Children.Add(body);

        var chip = new Button
        {
            Content = content,
            Padding = new Thickness(0),
            MinHeight = 0,
            MinWidth = 0,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Background = Res("ControlFillColorSecondaryBrush"),
        };
        AutomationProperties.SetName(chip, row.AutomationName(now));
        ToolTipService.SetToolTip(chip, ChipTip(row, overdue));
        chip.Click += async (_, _) => await ActivityDialogs.EditAsync(XamlRoot, row.Id);
        chip.Tapped += (_, e) => e.Handled = true;   // the cell below (new appointment) must not react
        chip.GotFocus += (_, _) => _focusDate = row.Start.Date;
        ActivityMenus.Attach(chip, row);
        return chip;
    }

    private Panel BuildMonth(IReadOnlyList<CalendarDay> days)
    {
        var grid = new Grid();
        for (var c = 0; c < 7; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var c = 0; c < 7; c++)
        {
            var header = Cell(new TextBlock { Text = days[c].Date.ToString("ddd", L10n.Culture), FontWeight = FontWeights.SemiBold, Foreground = Res("TextFillColorSecondaryBrush") });
            Grid.SetColumn(header, c);
            grid.Children.Add(header);
        }
        var rows = days.Count / 7;
        for (var r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 96 });

        for (var i = 0; i < days.Count; i++)
        {
            var day = days[i];
            var stack = new StackPanel { Spacing = 2 };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            head.Children.Add(DayNumber(day, day.Date.Day.ToString(), square: true, muted: !day.InPeriod));
            if (day.HolidayName is { } holidayName) head.Children.Add(HolidayLabel(holidayName));
            stack.Children.Add(head);
            foreach (var item in day.Items.Take(MonthMaxItems))
                stack.Children.Add(MakeChip(item, ChipKind.Month));   // wraps to two lines before the ellipsis
            if (day.Items.Count > MonthMaxItems)
            {
                var date = day.Date;
                var more = new HyperlinkButton
                {
                    Content = new TextBlock { Text = L10n.Format("Calendar.More", day.Items.Count - MonthMaxItems), FontSize = 13 },
                    Padding = new Thickness(4, 0, 4, 0),
                    MinHeight = 0,
                };
                AutomationProperties.SetName(more, L10n.Format("Calendar.MoreName", day.Items.Count - MonthMaxItems, L10n.WeekdayDayMonth(date)));
                more.Click += async (_, _) => await ViewModel.ShowDayAsync(date);
                more.GotFocus += (_, _) => _focusDate = date;
                stack.Children.Add(more);
            }

            var cell = Cell(stack);
            if (day.IsOffDay) cell.Background = OffDayBrush;
            var start = day.Date.AddHours(9);
            cell.Tapped += async (_, e) => { e.Handled = true; await NewAtAsync(start, false); };
            Grid.SetRow(cell, 1 + i / 7);
            Grid.SetColumn(cell, i % 7);
            grid.Children.Add(cell);
        }
        return grid;
    }

    /// <summary>The name of a public holiday (flag icon + text): in the all-day row of week and day view, next to the day number in the month.</summary>
    private static UIElement HolidayLabel(string name)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(Icon("", Res("TextFillColorSecondaryBrush"), 11));   // flag
        panel.Children.Add(new TextBlock
        {
            Text = name, FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        });
        ToolTipService.SetToolTip(panel, L10n.Format("Calendar.Holiday", name));
        AutomationProperties.SetName(panel, L10n.Format("Calendar.Holiday", name));
        return panel;
    }

    /// <summary>A line under the toolbar: the colors of the appointment types, red for overdue, the shading of weekends and holidays.</summary>
    private UIElement BuildLegend()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(2, 0, 0, 0) };
        UIElement Entry(string colorHex, string text, string tip)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            item.Children.Add(new Border { Width = 4, Height = 14, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Ui.ParseColor(colorHex)) });
            item.Children.Add(new TextBlock { Text = text, FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center });
            ToolTipService.SetToolTip(item, tip);
            return item;
        }
        panel.Children.Add(Entry(ActivityText.ActivityColor(Regard.Core.ActivityTypes.Call), L10n.Get("Calendar.Legend.Call"), L10n.Get("Calendar.LegendTip.Call")));
        panel.Children.Add(Entry(ActivityText.ActivityColor(Regard.Core.ActivityTypes.Meeting), L10n.Get("Calendar.Legend.Meeting"), L10n.Get("Calendar.LegendTip.Meeting")));
        panel.Children.Add(Entry(ActivityText.ActivityColor(Regard.Core.ActivityTypes.Task), L10n.Get("Calendar.Legend.Task"), L10n.Get("Calendar.LegendTip.Task")));
        panel.Children.Add(Entry("#D32F2F", L10n.Get("Ui.Overdue"), L10n.Get("Calendar.LegendTip.Overdue")));
        var shade = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        shade.Children.Add(new Border
        {
            Width = 14, Height = 14, CornerRadius = new CornerRadius(2), Background = OffDayBrush,
            BorderBrush = Res("DividerStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
        });
        shade.Children.Add(new TextBlock { Text = L10n.Get("Calendar.Legend.OffDay"), FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center });
        ToolTipService.SetToolTip(shade, L10n.Get("Calendar.LegendTip.OffDay"));
        panel.Children.Add(shade);
        return panel;
    }

    /// <summary>Day number (month) or day title (week/day view) as a button; today is highlighted. Click or Enter opens the day view.</summary>
    private UIElement DayNumber(CalendarDay day, string text, bool square = false, bool muted = false)
    {
        // Every day number sits in a box of the same height (24 px; month: 24 x 24), today only adds the filled circle:
        // the number and the items below never shift.
        var label = new TextBlock
        {
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = day.IsToday ? FontWeights.Bold : FontWeights.Normal,
        };
        if (day.IsToday) label.Foreground = Res("TextOnAccentFillColorPrimaryBrush");
        else if (muted) label.Foreground = Res("TextFillColorSecondaryBrush");   // days of the neighbour months: gray, but with the full contrast of secondary text (no opacity trick)
        var element = new Border
        {
            Height = DayBoxSize,
            MinWidth = DayBoxSize,
            CornerRadius = new CornerRadius(DayBoxSize / 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = square ? new Thickness(0) : new Thickness(8, 0, 8, 0),
            Background = day.IsToday ? Res("AccentFillColorDefaultBrush") : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Child = label,
        };
        if (square) element.Width = DayBoxSize;
        var date = day.Date;
        var button = new Button
        {
            Content = element,
            Padding = new Thickness(0),
            MinHeight = 0,
            MinWidth = 0,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            CornerRadius = new CornerRadius(DayBoxSize / 2),
        };
        var name = L10n.WeekdayDayMonth(date) + (day.IsToday ? ", " + L10n.Get("Ui.Today") : "");
        AutomationProperties.SetName(button, day.Items.Count == 0
            ? L10n.Format("Calendar.DayNameEmpty", name)
            : L10n.Format("Calendar.DayName", name, day.Items.Count));
        button.Click += async (_, _) => await ViewModel.ShowDayAsync(date);
        button.Tapped += (_, e) => e.Handled = true;
        button.GotFocus += (_, _) => _focusDate = date;
        return button;
    }

    private Panel BuildTimeGrid(IReadOnlyList<CalendarDay> days)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // day titles
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // all-day row
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        AddColumns(root, days.Count);

        // day titles and all-day row
        var gutterTitle = Cell(new TextBlock(), new Thickness(0, 0, 1, 1));
        root.Children.Add(gutterTitle);
        var allDayLabel = Cell(new TextBlock { Text = L10n.Get("Activity.AllDay"), FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush"), TextWrapping = TextWrapping.Wrap }, new Thickness(0, 0, 1, 1));
        Grid.SetRow(allDayLabel, 1);
        root.Children.Add(allDayLabel);

        for (var i = 0; i < days.Count; i++)
        {
            var day = days[i];
            var title = Cell(DayNumber(day, L10n.ShortWeekdayDay(day.Date)));
            if (day.IsOffDay) title.Background = OffDayBrush;
            Grid.SetColumn(title, i + 1);
            root.Children.Add(title);

            var banner = new StackPanel { Spacing = 2, MinHeight = 24 };
            // the holiday name sits in the all-day row, above the all-day appointments
            if (day.HolidayName is { } holidayName) banner.Children.Add(HolidayLabel(holidayName));
            foreach (var item in day.BannerItems) banner.Children.Add(MakeChip(item, ChipKind.Banner));
            var bannerCell = Cell(banner);
            if (day.IsOffDay) bannerCell.Background = OffDayBrush;
            var date = day.Date;
            bannerCell.Tapped += async (_, e) => { e.Handled = true; await NewAtAsync(date, true); };
            Grid.SetRow(bannerCell, 1);
            Grid.SetColumn(bannerCell, i + 1);
            root.Children.Add(bannerCell);
        }

        // time grid
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var timeGrid = new Grid { Height = (TimeGridLayout.LastHour - TimeGridLayout.FirstHour) * HourHeight };
        AddColumns(timeGrid, days.Count);

        var hours = new Grid();
        for (var h = TimeGridLayout.FirstHour; h < TimeGridLayout.LastHour; h++)
        {
            hours.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HourHeight) });
            var label = new TextBlock
            {
                Text = new DateTime(2000, 1, 1, h, 0, 0).ToString("t", L10n.Culture), FontSize = 12, Foreground = Res("TextFillColorSecondaryBrush"),
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 8, 0),
            };
            Grid.SetRow(label, h - TimeGridLayout.FirstHour);
            hours.Children.Add(label);
        }
        timeGrid.Children.Add(hours);

        for (var i = 0; i < days.Count; i++)
        {
            var column = BuildDayColumn(days[i]);
            Grid.SetColumn(column, i + 1);
            timeGrid.Children.Add(column);
        }
        scroll.Content = timeGrid;
        ScrollToWorkHours(scroll, days);
        Grid.SetRow(scroll, 2);
        Grid.SetColumnSpan(scroll, days.Count + 1);
        root.Children.Add(scroll);
        return root;
    }

    /// <summary>
    /// Opening or changing the view scrolls the grid to the current hour (or 07:00); rebuilding the same view after a change keeps where the
    /// user was. Needs the layout, so it runs after the grid is loaded.
    /// </summary>
    private void ScrollToWorkHours(ScrollViewer scroll, IReadOnlyList<CalendarDay> days)
    {
        var key = ViewModel.Mode + "|" + days[0].Date.ToString("yyyy-MM-dd");
        var sameView = key == _scrollKey;   // _scrollKey is only set once a grid really was scrolled (a grid that was replaced before its layout does not count)
        var target = sameView
            ? _scrollOffset
            : (TimeGridLayout.FirstVisibleHour(days.Any(d => d.IsToday), DateTime.Now) - TimeGridLayout.FirstHour) * HourHeight;
        var done = false;
        var settleUntil = DateTime.UtcNow.AddSeconds(2);
        void Apply()
        {
            if (scroll.ExtentHeight <= 0) return;
            done = true;
            _scrollKey = key;
            scroll.ChangeView(null, target, null, disableAnimation: true);   // clamped to the end by the control itself
        }
        scroll.Loaded += (_, _) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Apply);
        // The window may still get its final size right after the start: for a moment a size change scrolls to the target again.
        scroll.SizeChanged += (_, _) => { if (!done || DateTime.UtcNow < settleUntil) Apply(); };
        scroll.ViewChanged += (_, e) => { if (done && !e.IsIntermediate) _scrollOffset = scroll.VerticalOffset; };
    }

    private static void AddColumns(Grid grid, int days)
    {
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(GutterWidth) });
        for (var i = 0; i < days; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
    }

    /// <summary>Hour lines plus a canvas with the timed items; overlapping items stand side by side.</summary>
    private FrameworkElement BuildDayColumn(CalendarDay day)
    {
        var host = new Grid();
        // weekends and public holidays: a subtle background over the whole column
        if (day.IsOffDay) host.Background = OffDayBrush;
        var lines = new Grid();
        for (var h = TimeGridLayout.FirstHour; h < TimeGridLayout.LastHour; h++)
        {
            lines.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HourHeight) });
            var line = new Border
            {
                BorderBrush = Res("DividerStrokeColorDefaultBrush"),
                BorderThickness = new Thickness(0, 0, 1, 1),
            };
            Grid.SetRow(line, h - TimeGridLayout.FirstHour);
            lines.Children.Add(line);
        }
        host.Children.Add(lines);

        var canvas = new Canvas { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        var placed = TimeGridLayout.Place(day.TimedItems);
        var visuals = new List<(PlacedItem Item, Button Chip, double Height)>();
        foreach (var p in placed)
        {
            var height = Math.Max(24, p.HeightMinutes / 60 * HourHeight - 2);
            var chip = MakeChip(p.Row, ChipKind.Timed, height);
            canvas.Children.Add(chip);
            visuals.Add((p, chip, height));
        }

        Border? nowLine = null;
        if (day.IsToday)
        {
            var now = DateTime.Now;
            if (now.Hour >= TimeGridLayout.FirstHour && now.Hour < TimeGridLayout.LastHour)
            {
                // the accent color, not red: red is reserved for "überfällig"
                nowLine = new Border { Height = 2, Background = Res("AccentFillColorDefaultBrush"), IsHitTestVisible = false };
                Canvas.SetTop(nowLine, (now.TimeOfDay.TotalMinutes - TimeGridLayout.FirstHour * 60) / 60 * HourHeight - 1);
                canvas.Children.Add(nowLine);
            }
        }

        canvas.SizeChanged += (_, e) =>
        {
            foreach (var (item, chip, height) in visuals)
            {
                var width = e.NewSize.Width / item.Columns;
                Canvas.SetLeft(chip, item.Column * width + 1);
                Canvas.SetTop(chip, item.TopMinutes / 60 * HourHeight + 1);
                chip.Width = Math.Max(10, width - 4);
                chip.Height = height;
            }
            if (nowLine != null) nowLine.Width = e.NewSize.Width;
        };
        var date = day.Date;
        canvas.Tapped += async (_, e) =>
        {
            var minutes = TimeGridLayout.FirstHour * 60 + e.GetPosition(canvas).Y / HourHeight * 60;
            minutes = Math.Floor(minutes / 30) * 30;   // snap to half hours
            await NewAtAsync(date.AddMinutes(minutes), false);
        };
        host.Children.Add(canvas);
        return host;
    }
}
