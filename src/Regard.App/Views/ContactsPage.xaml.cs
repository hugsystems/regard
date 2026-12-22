using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.Core.Models;
using Regard.Core.Search;
using Windows.System;

namespace Regard.App.Views;

public sealed partial class ContactsPage : Page
{
    private bool _initialized;
    private int _seenStatusVersion;
    private string? _lastExport;
    private readonly Dictionary<ContactSortColumn, (Button Button, string Label)> _headers;
    private readonly string[] _tabs = ["overview", "history", "appointments", "notes", "files"];

    public ContactsViewModel ViewModel { get; } = App.GetService<ContactsViewModel>();

    /// <summary>Tooltip of the company column: full name, city on a second line (tells apart equal truncated names).</summary>
    public static string CompanyTip(string? company, string? city)
    {
        var name = ContactFormat.Dash(company);
        return string.IsNullOrWhiteSpace(city) ? name : name + "\n" + city;
    }

    public ContactsPage()
    {
        InitializeComponent();
        _headers = new()
        {
            [ContactSortColumn.Company] = (HeaderCompany, L10n.Get("Contacts.Col.Company")),
            [ContactSortColumn.Name] = (HeaderName, L10n.Get("Contacts.Col.Name")),
            [ContactSortColumn.Zip] = (HeaderZip, L10n.Get("Contacts.Col.Zip")),
            [ContactSortColumn.City] = (HeaderCity, L10n.Get("Contacts.Col.City")),
            [ContactSortColumn.Status] = (HeaderStatus, L10n.Get("Contacts.Col.Status")),
            [ContactSortColumn.Phone] = (HeaderPhone, L10n.Get("Contacts.Col.Phone")),
            [ContactSortColumn.LastReached] = (HeaderLastReached, L10n.Get("Contacts.Col.LastReached")),
        };
        UpdateHeaders();
        // Buttons whose text may be hidden in the narrow layout keep their name for the screen reader and as tooltip.
        NameButton(SavedButton, "Contacts_SavedSearchesText.Text");
        NameButton(TrashToggle, "Contacts_TrashText.Text");
        NameButton(ExportButton, "Contacts_ExportText.Text");
        NameButton(NewButton, "Contacts_NewText.Text");
        FilterField.ItemsSource = ContactFilterText.Fields.Select(ContactFilterText.FieldName).ToList();
        FilterOperator.ItemsSource = ContactFilterText.Operators.Select(ContactFilterText.OperatorName).ToList();
        FilterField.SelectedIndex = 0;
        FilterOperator.SelectedIndex = 0;

        ViewModel.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(ContactsViewModel.SortColumn) or nameof(ContactsViewModel.SortDescending): UpdateHeaders(); break;
                case nameof(ContactsViewModel.Selected): UpdateSelection(); break;
                case nameof(ContactsViewModel.Detail): UpdateDetailHeader(); break;
                case nameof(ContactsViewModel.Error): ShowError(ViewModel.Error); break;
            }
        };
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (!_initialized)
        {
            _initialized = true;
            await ViewModel.InitializeAsync();
            // --select N (screenshots): show the detail of the N-th contact.
            if (App.StartArgs.Select is { } n && n < ViewModel.Rows.Count) ViewModel.Selected = ViewModel.Rows[n];
            // --tab key (screenshots, hidden option): show this detail tab first.
            if (App.StartArgs.Tab is { } tab)
            {
                await Task.Delay(500);   // the detail pane is created when the selection is shown
                ShowTab(tab);
            }
            // --dialog new-contact|edit-contact (screenshots, hidden option): open the contact editor.
            if (App.StartArgs.Dialog is { } dialog)
            {
                await Task.Delay(500);
                if (dialog is "new-contact" or "new-contact-save") _ = EditAsync(null);
                else if (dialog == "edit-contact") _ = EditAsync(ViewModel.Selected?.Id);
            }
            // Keyboard focus belongs to the work area, not to the navigation item (which would show a black focus frame at start).
            SearchBox.Focus(FocusState.Programmatic);
        }
        // "Zum Kontakt wechseln" from the calendar or the task list passes the contact id.
        if (e.Parameter is long contactId)
        {
            if (ViewModel.ShowDeleted) ViewModel.ShowDeleted = false;
            await ViewModel.ReloadAfterEditAsync(contactId);
            if (!string.IsNullOrEmpty(SearchBox.Text) && !ViewModel.HasFilters) SearchBox.Text = "";
        }
    }

    // ------------------------------------------------------------------ list

    /// <summary>Header text with a small arrow on the column that is sorted.</summary>
    private void UpdateHeaders()
    {
        foreach (var (column, (button, label)) in _headers)
        {
            var sorted = column == ViewModel.SortColumn;
            // A small Fluent chevron (up = ascending, down = descending) instead of a black triangle character.
            var header = new Grid { ColumnSpacing = 5, HorizontalAlignment = HorizontalAlignment.Stretch };   // text cut with an ellipsis when the column is narrow, chevron stays
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(new TextBlock { Text = label, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            if (sorted)
            {
                var chevron = new FontIcon { Glyph = ViewModel.SortDescending ? "" : "", FontSize = 10, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(chevron, 1);
                header.Children.Add(chevron);
            }
            button.Content = header;
            // The arrow is only a picture: the screen reader gets the column name, the sort direction and what a click does.
            AutomationProperties.SetName(button, ContactFormat.HeaderName(label, sorted, ViewModel.SortDescending));
            AutomationProperties.SetHelpText(button, L10n.Get("Contacts.SortHint"));
            var tip = column switch
            {
                ContactSortColumn.LastReached => L10n.Get("Contacts.Col.LastReachedTip"),
                ContactSortColumn.Status => L10n.Get("Contacts.Col.StatusTip"),
                _ => L10n.Get("Contacts.SortHint"),
            };
            ToolTipService.SetToolTip(button, tip);
        }
    }

    private static void NameButton(ButtonBase button, string key)
    {
        var text = L10n.Get(key);
        AutomationProperties.SetName(button, text);
        ToolTipService.SetToolTip(button, text);
    }

    // ------------------------------------------------------------------ layout: wide = list + detail column, narrow = detail over the list

    /// <summary>Below this page width the detail pane lies over the right edge of the list instead of taking a column.</summary>
    private const double NarrowBelow = 1040;

    private bool _narrow;
    private bool _layoutApplied;
    private bool _detailDismissed;

    private void Page_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyLayout();

    private void ApplyLayout()
    {
        var narrow = ActualWidth > 0 && ActualWidth < NarrowBelow;
        if (!_layoutApplied || narrow != _narrow)
        {
            _layoutApplied = true;
            _narrow = narrow;
            ListColumn.MinWidth = narrow ? 0 : 420;
            DetailColumn.Width = narrow ? new GridLength(0) : new GridLength(360);
            MainGrid.ColumnSpacing = narrow ? 0 : 12;
            Grid.SetColumn(DetailCard, narrow ? 0 : 1);
            Grid.SetColumnSpan(DetailCard, narrow ? 2 : 1);
            DetailCard.HorizontalAlignment = narrow ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
            DetailCard.Width = narrow ? 360 : double.NaN;
            // Over the list the card must not be see-through.
            DetailCard.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[narrow ? "SolidBackgroundFillColorSecondaryBrush" : "CardBackgroundFillColorDefaultBrush"];
            DetailClose.Visibility = Ui.Show(narrow);
            // Buttons without room for their text show only the icon (name and tooltip stay).
            SavedText.Visibility = TrashText.Visibility = ExportText.Visibility = Ui.Hide(narrow);
            CountLabel.Visibility = Ui.Hide(narrow && !ViewModel.HasFilters);   // the "Alle (n)" chip carries the number; the chips get the room
        }
        UpdateDetailVisibility();
    }

    private void UpdateDetailVisibility()
    {
        var detailShown = !_narrow || (ViewModel.HasSelection && !_detailDismissed);
        DetailCard.Visibility = Ui.Show(detailShown);
        // Narrow layout: the list ends where the detail pane begins (the pane does not hide columns); with few columns left it reflows, see ApplyColumns.
        ListCard.Margin = _narrow && detailShown ? new Thickness(0, 0, DetailCard.Width + 12, 0) : new Thickness(0);
    }

    // ------------------------------------------------------------------ list columns: all seven, or five (ZIP stays) when the list is narrow

    /// <summary>Below this list width phone and "Zuletzt erreicht" are hidden first; company, name, ZIP (people look for contacts by ZIP), city and status stay.</summary>
    private const double CompactColumnsBelow = 600;

    private static readonly int[] ColumnsHiddenWhenCompact = [5, 6];
    private static readonly string[] ColumnKeys = ["ColCompany", "ColName", "ColZip", "ColCity", "ColStatus", "ColPhone", "ColReached"];
    private bool _compactColumns;

    private void ListCard_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width > 0 && e.NewSize.Width < CompactColumnsBelow;
        if (compact == _compactColumns) return;
        _compactColumns = compact;
        ApplyColumns(HeaderGrid);
        if (ContactList.ItemsPanelRoot is Panel panel)
            foreach (var container in panel.Children.OfType<ListViewItem>()) ApplyColumns(container.ContentTemplateRoot as Grid);
    }

    /// <summary>Hides or shows the columns that give way in the compact layout (header and rows use the same grid layout).</summary>
    private void ApplyColumns(Grid? grid)
    {
        if (grid is null || grid.ColumnDefinitions.Count != ColumnKeys.Length) return;
        foreach (var index in ColumnsHiddenWhenCompact)
            grid.ColumnDefinitions[index].Width = _compactColumns ? new GridLength(0) : (GridLength)Resources[ColumnKeys[index]];
        foreach (var child in grid.Children.OfType<FrameworkElement>())
            if (ColumnsHiddenWhenCompact.Contains(Grid.GetColumn(child))) child.Visibility = Ui.Show(!_compactColumns);
    }

    private void AllStatus_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SelectAllStatuses();
        AllStatusChip.IsChecked = true;
    }

    private void DetailClose_Click(object sender, RoutedEventArgs e)
    {
        _detailDismissed = true;
        UpdateDetailVisibility();
        ContactList.Focus(FocusState.Programmatic);
    }

    /// <summary>Narrow layout: a click or Enter on the selected row shows its detail pane again after it was closed.</summary>
    private void ShowDetailAgain()
    {
        if (!_detailDismissed) return;
        _detailDismissed = false;
        UpdateDetailVisibility();
    }

    private void ContactList_Tapped(object sender, TappedRoutedEventArgs e) => ShowDetailAgain();

    private void ContactList_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter) ShowDetailAgain();
    }

    // ------------------------------------------------------------------ list rows: screen reader names and context menu

    private void ContactList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not ContactListRow row) return;
        // Without this the screen reader only says the type name of the row.
        AutomationProperties.SetName(args.ItemContainer, ContactFormat.AutomationName(row));
        ApplyColumns(args.ItemContainer.ContentTemplateRoot as Grid);
        args.ItemContainer.ContextRequested -= Row_ContextRequested;
        args.ItemContainer.ContextRequested += Row_ContextRequested;
    }

    private void Row_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not ListViewItem { Content: ContactListRow row }) return;
        args.Handled = true;
        ViewModel.Selected = row;   // the menu acts on the row that was clicked
        var menu = new MenuFlyout();
        if (!ViewModel.ShowDeleted)
        {
            menu.Items.Add(MenuItem("Contacts_QuickCall.Content", "", "A", VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => _ = QuickCallAsync()));
            menu.Items.Add(MenuItem("Contacts_QuickAppointment.Content", "", "T", VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => _ = QuickAppointmentAsync()));
            menu.Items.Add(MenuItem("Contacts_QuickNote.Content", "", null, VirtualKeyModifiers.None, QuickNote));
            var mail = MenuItem("Contacts_MenuMail.Text", "\uE715", "M", VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => _ = WriteMailAsync((FrameworkElement)sender));
            mail.IsEnabled = !string.IsNullOrWhiteSpace(row.MainEmail);
            menu.Items.Add(mail);
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(MenuItem("Contacts_Edit.Content", ActivityText.EditGlyph, null, VirtualKeyModifiers.None, () => _ = EditAsync(row.Id)));
            menu.Items.Add(MenuItem("Contacts_Delete.Content", ActivityText.DeleteGlyph, null, VirtualKeyModifiers.None, () => _ = ViewModel.DeleteSelectedAsync()));
        }
        else
        {
            menu.Items.Add(MenuItem("Contacts_Restore.Content", "", null, VirtualKeyModifiers.None, () => _ = ViewModel.RestoreSelectedAsync()));
        }
        if (args.TryGetPosition(sender, out var point)) menu.ShowAt(sender, point);
        else menu.ShowAt((FrameworkElement)sender);
    }

    private static MenuFlyoutItem MenuItem(string key, string glyph, string? accelerator, VirtualKeyModifiers modifiers, Action invoke)
    {
        var item = new MenuFlyoutItem { Text = L10n.Get(key), Icon = new FontIcon { Glyph = glyph } };
        // The shortcut is only displayed here; the page accelerators do the work.
        if (accelerator is { Length: 1 } && modifiers != VirtualKeyModifiers.None)
            item.KeyboardAcceleratorTextOverride = (modifiers.HasFlag(VirtualKeyModifiers.Control) ? L10n.Get("Keys.Ctrl") + "+" : "") + (modifiers.HasFlag(VirtualKeyModifiers.Shift) ? L10n.Get("Keys.Shift") + "+" : "") + accelerator;
        item.Click += (_, _) => invoke();
        return item;
    }

    // ------------------------------------------------------------------ quick actions

    private ContactListRow? SelectedForAction => ViewModel.CanEditSelected ? ViewModel.Selected : null;

    private async void QuickCall_Click(object sender, RoutedEventArgs e) => await QuickCallAsync();

    private async void QuickCall_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await QuickCallAsync();
    }

    /// <summary>"Anruf notieren": a small dialog (type Anruf, time now, focus on the result, Enter saves), at most two actions.</summary>
    private async Task QuickCallAsync()
    {
        if (SelectedForAction is not { } row) return;
        var vm = App.GetService<QuickCallViewModel>();
        vm.Initialize(row.Id, ContactFormat.Title(row));
        var dialog = new QuickCallDialog(vm) { XamlRoot = XamlRoot };
        if (!await ActivityDialogs.ShowDialogAsync(dialog)) return;
        ShowNotice(L10n.Format("Quick.CallDone", ContactFormat.Title(row)));
    }

    private async void QuickAppointment_Click(object sender, RoutedEventArgs e) => await QuickAppointmentAsync();

    private async void QuickAppointment_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await QuickAppointmentAsync();
    }

    /// <summary>"Termin planen": the appointment dialog with this contact already linked, starting at the next half hour.</summary>
    private async Task QuickAppointmentAsync()
    {
        if (SelectedForAction is not { } row) return;
        var now = DateTime.Now;
        var start = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0).AddMinutes(now.Minute < 30 ? 30 : 60);
        await ActivityDialogs.NewAsync(XamlRoot, start, false, row.Id);
    }

    private async void QuickMail_Click(object sender, RoutedEventArgs e) => await WriteMailAsync(QuickMailButton);

    private async void QuickMail_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await WriteMailAsync(QuickMailButton);
    }

    private async void OverviewMail_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string address } && address.Length > 0) await SendMailAsync(address);
    }

    /// <summary>
    /// "E-Mail schreiben": one address opens the mail program at once, several give a small menu to pick from, none says so. The list row only knows
    /// the main address, so the whole contact is read first.
    /// </summary>
    private async Task WriteMailAsync(FrameworkElement anchor)
    {
        if (SelectedForAction is not { } row) return;
        try
        {
            var contact = ViewModel.Detail is { } d && d.Id == row.Id ? d : await ViewModel.LoadContactAsync(row.Id);
            var targets = contact is null ? [] : MailActions.Targets(contact);
            if (targets.Count == 0) { ShowError(L10n.Get("Mail.NoAddress")); return; }
            if (targets.Count == 1) { await SendMailAsync(targets[0].Address); return; }
            var menu = new MenuFlyout();
            foreach (var target in targets)
            {
                var item = new MenuFlyoutItem { Text = target.MenuText, Icon = new FontIcon { Glyph = "\uE715" } };
                var address = target.Address;
                item.Click += async (_, _) => await SendMailAsync(address);
                menu.Items.Add(item);
            }
            menu.ShowAt(anchor);
        }
        catch (Exception ex)
        {
            ShowError(Regard.Core.UserMessages.Describe(ex));
        }
    }

    private async Task SendMailAsync(string address)
    {
        var result = await MailLauncher.WriteAsync(address);
        if (!result.Started) ShowError(result.Message);
    }

    private void QuickNote_Click(object sender, RoutedEventArgs e) => QuickNote();

    /// <summary>"Notiz": shows the notes tab and puts the cursor into the field for a new note.</summary>
    private void QuickNote()
    {
        if (SelectedForAction is null) return;
        ShowTab("notes");
        DispatcherQueue.TryEnqueue(() => TabNotes.FocusNewNote());
    }

    private void ShowNotice(string message)
    {
        NoticeBar.Message = message;
        NoticeBar.IsOpen = true;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(8);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => NoticeBar.IsOpen = false;
        timer.Start();
    }

    private void EmptyDemo_Click(object sender, RoutedEventArgs e) =>
        _ = ActivityDialogs.ShowMessageAsync(XamlRoot, L10n.Get("Contacts.DemoText"), L10n.Get("Contacts.DemoTitle"));

    // ------------------------------------------------------------------ data export of one person

    private async void PersonExport_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedForAction is not { } row) return;
        try
        {
            var name = ContactFormat.Title(row);
            var path = await Pickers.SaveAsync(L10n.Format("Person.ExportFileName", SafeFileName(name)), L10n.Get("Person.ExportFileType"), ".zip");
            if (path is null) return;
            var result = await App.GetService<Regard.Core.Services.PersonExportService>().ExportAsync(row.Id, path);
            _lastExport = result.Path;
            ExportBar.Message = L10n.Format("Person.ExportDone", name, result.Path);
            ExportBar.IsOpen = true;
        }
        catch (Exception ex)
        {
            ShowError(L10n.Format("Person.ExportFailed", Regard.Core.UserMessages.Describe(ex)));
        }
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return clean.Length > 60 ? clean[..60] : clean;
    }

    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<ContactSortColumn>(tag, out var column)) ViewModel.SortBy(column);
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput) ViewModel.SearchText = sender.Text;
    }

    private void FocusSearch_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        SearchBox.Focus(FocusState.Programmatic);
        args.Handled = true;
    }

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearFilters();
        SearchBox.Text = "";
    }

    private void ShowError(string? message)
    {
        ErrorBar.Message = message ?? "";
        ErrorBar.IsOpen = message is not null;
    }

    // ------------------------------------------------------------------ filter flyout and saved searches

    private void FilterFlyout_Opening(object? sender, object e)
    {
        FilterValue.Text = "";
        FilterValue.IsEnabled = true;
        // The value box takes the focus when the flyout is shown.
        DispatcherQueue.TryEnqueue(() => FilterValue.Focus(FocusState.Programmatic));
    }

    private void FilterOperator_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var isEmpty = FilterOperator.SelectedIndex >= 0 && ContactFilterText.Operators[FilterOperator.SelectedIndex] == ConditionOperator.IsEmpty;
        FilterValue.IsEnabled = !isEmpty;
        if (isEmpty) FilterValue.Text = "";
    }

    private async void FilterApply_Click(object sender, RoutedEventArgs e) => await ApplyFilterAsync();

    private async void FilterValue_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await ApplyFilterAsync(); }
    }

    private async Task ApplyFilterAsync()
    {
        if (FilterField.SelectedIndex < 0 || FilterOperator.SelectedIndex < 0) return;
        var op = ContactFilterText.Operators[FilterOperator.SelectedIndex];
        if (op != ConditionOperator.IsEmpty && string.IsNullOrWhiteSpace(FilterValue.Text)) return;
        await ViewModel.AddConditionAsync(ContactFilterText.Fields[FilterField.SelectedIndex], op, FilterValue.Text);
        FilterFlyout.Hide();
    }

    private async void RemoveCondition_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ConditionChip chip }) await ViewModel.RemoveConditionAsync(chip);
    }

    private async void SavedApply_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: SavedSearch search }) return;
        await ViewModel.ApplySavedSearchAsync(search);
        SearchBox.Text = ViewModel.SearchText;
        SavedButton.Flyout?.Hide();
    }

    private async void SavedDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SavedSearch search }) await ViewModel.DeleteSavedSearchAsync(search);
    }

    private async void SaveSearch_Click(object sender, RoutedEventArgs e) => await SaveSearchAsync();

    private async void SaveSearchName_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await SaveSearchAsync(); }
    }

    private async Task SaveSearchAsync()
    {
        if (string.IsNullOrWhiteSpace(SaveSearchName.Text)) return;
        await ViewModel.SaveCurrentSearchAsync(SaveSearchName.Text);
        SaveSearchName.Text = "";
    }

    // ------------------------------------------------------------------ detail pane

    private void UpdateSelection()
    {
        var id = ViewModel.Selected?.Id;
        _detailDismissed = false;   // a new selection shows the detail pane again (narrow layout)
        UpdateDetailVisibility();
        // The hosted parts show the data of the selected contact (they load when the id changes).
        TabNotes.ContactId = id ?? 0;
        PartHost.SetContact(TabHistory, id);
        PartHost.SetContact(TabAppointments, id);
        PartHost.SetContact(TabFiles, id);
        UpdateDetailHeader();
    }

    private void UpdateDetailHeader()
    {
        if (ViewModel.Selected is not { } row) return;
        DetailTitle.Text = ContactFormat.Title(row);
        QuickMailButton.IsEnabled = !string.IsNullOrWhiteSpace(row.MainEmail) || MailActions.HasTargets(ViewModel.Detail);
        var hasStatus = !string.IsNullOrWhiteSpace(row.StatusLabel);
        DetailBadge.Visibility = Ui.Show(hasStatus);
        if (!hasStatus) return;
        DetailBadge.Background = StatusBadge.Fill(row.StatusColor);
        DetailBadgeText.Text = row.StatusLabel;
        DetailBadgeText.Foreground = StatusBadge.Text(row.StatusColor);
    }

    private void DetailTabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var index = sender.Items.IndexOf(sender.SelectedItem);
        if (index < 0) return;
        TabOverview.Visibility = Ui.Show(index == 0);
        TabHistory.Visibility = Ui.Show(index == 1);
        TabAppointments.Visibility = Ui.Show(index == 2);
        TabNotes.Visibility = Ui.Show(index == 3);
        TabFiles.Visibility = Ui.Show(index == 4);
        // The parts are created when their tab is shown for the first time.
        var id = ViewModel.Selected?.Id;
        if (index == 1) { PartHost.Show(TabHistory, "HistoryTab", "Contacts.HistoryPlaceholder"); PartHost.SetContact(TabHistory, id); }
        if (index == 2) { PartHost.Show(TabAppointments, "ContactActivitiesTab", "Contacts.AppointmentsPlaceholder"); PartHost.SetContact(TabAppointments, id); }
        if (index == 4) { PartHost.Show(TabFiles, "ContactFilesTab", "Contacts.FilesPlaceholder"); PartHost.SetContact(TabFiles, id); }
    }

    /// <summary>Test and screenshot hook: shows the tab with this key (overview, history, appointments, notes, files).</summary>
    public void ShowTab(string key)
    {
        var index = Array.IndexOf(_tabs, key);
        if (index >= 0) DetailTabs.SelectedItem = DetailTabs.Items[index];
    }

    // ------------------------------------------------------------------ edit, new, delete, restore

    private async void NewContact_Click(object sender, RoutedEventArgs e) => await EditAsync(null);

    private async void NewContact_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (!ViewModel.ShowDeleted) await EditAsync(null);
    }

    private async void Edit_Click(object sender, RoutedEventArgs e) => await EditAsync(ViewModel.Selected?.Id);

    private async void ContactList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ViewModel.CanEditSelected) await EditAsync(ViewModel.Selected?.Id);
    }

    /// <summary>Opens the editor for a contact (null = new contact) and reloads the list after saving.</summary>
    private async Task EditAsync(long? id)
    {
        try
        {
            _seenStatusVersion = StatusChanges.Version;
            var contact = id is { } existing ? await ViewModel.LoadContactAsync(existing) : new Contact { Kind = Regard.Core.ContactKinds.Person };
            if (contact is null) return;
            var labelService = App.GetService<Regard.Core.Services.LabelService>();
            var tags = (await App.GetService<Regard.Core.Services.ContactService>().GetTagsAsync()).OrderByDescending(t => t.Count).Select(t => t.Name);
            var editor = new ContactEditorViewModel(contact, ViewModel.Statuses, App.GetService<Regard.Core.Services.ContactService>(), tags,
                App.GetService<Regard.Core.Services.StatusService>(), labelService, await labelService.LoadCatalogAsync());
            var dialog = new ContactEditorDialog(editor, XamlRoot);
            await dialog.ShowAsync();
            // A status created inside the editor must show up as filter chip and in the list.
            if (StatusChanges.Version != _seenStatusVersion) await ViewModel.InitializeAsync();
            if (dialog.SavedContactId is { } saved) await ViewModel.ReloadAfterEditAsync(saved);
        }
        catch (Exception ex)
        {
            ShowError(Regard.Core.UserMessages.Describe(ex));
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e) => await ViewModel.DeleteSelectedAsync();

    private async void Delete_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await ViewModel.DeleteSelectedAsync();
    }

    private async void Restore_Click(object sender, RoutedEventArgs e) => await ViewModel.RestoreSelectedAsync();

    // W3 P-D: recycle bin, delete for good (both ask first; the default button is "Abbrechen")

    private async Task<bool> ConfirmTrashAsync(string title, string text, string yes)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 },
            PrimaryButtonText = yes,
            CloseButtonText = L10n.Get("Trash.Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    /// <summary>"Ältere Sicherungen enthalten diesen Kontakt noch, bis sie durch neue ersetzt werden (bis zu N Tage)." as a new paragraph; empty when it cannot be read.</summary>
    private static async Task<string> BackupNoteAsync(bool plural)
    {
        try { return "\n\n" + BackupWording.PurgeNote(await App.GetService<Regard.Core.Backup.AutoBackupService>().GetSettingsAsync(), plural); }
        catch (Exception) { return ""; }   // the note is advice: never in the way of the dialog
    }

    private async void Purge_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is not { } row || !ViewModel.ShowDeleted) return;
        var note = await BackupNoteAsync(plural: false);
        if (!await ConfirmTrashAsync(L10n.Get("Trash.PurgeTitle"), L10n.Format("Trash.PurgeText", ContactFormat.Title(row)) + note, L10n.Get("Trash.PurgeYes"))) return;
        try { await ViewModel.PurgeSelectedAsync(); }
        catch (Exception ex) { ShowError(Regard.Core.UserMessages.Describe(ex)); }
    }

    private async void EmptyTrash_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.ShowDeleted) return;
        var count = ViewModel.Rows.Count;
        if (count == 0) { ShowError(L10n.Get("Trash.NothingToEmpty")); return; }
        var note = await BackupNoteAsync(plural: true);
        if (!await ConfirmTrashAsync(L10n.Get("Trash.EmptyTitle"), L10n.Format("Trash.EmptyText", count) + note, L10n.Get("Trash.EmptyYes"))) return;
        try { await ViewModel.EmptyTrashAsync(); }
        catch (Exception ex) { ShowError(Regard.Core.UserMessages.Describe(ex)); }
    }

    private async void Undo_Click(object sender, RoutedEventArgs e) => await ViewModel.UndoDeleteAsync();

    private void UndoBar_Closed(InfoBar sender, object args) => ViewModel.DismissUndo();

    // ------------------------------------------------------------------ export

    private async void Export_Click(object sender, RoutedEventArgs e) => await ExportAsync();

    private async void Export_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await ExportAsync();
    }

    private async Task ExportAsync()
    {
        try
        {
            var dialog = new ContactExportDialog(ViewModel.ExportColumns, ViewModel.Rows.Count, XamlRoot);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var path = await Pickers.SaveAsync(L10n.Format("Export.FileName", DateTime.Today.ToString("yyyy-MM-dd")), L10n.Get("Export.FileType"), ".xlsx");
            if (path is null) return;
            var count = await ViewModel.ExportAsync(path);
            _lastExport = path;
            ExportBar.Message = L10n.Format("Export.Done", count, path);
            ExportBar.IsOpen = true;
        }
        catch (Exception ex)
        {
            ShowError(L10n.Format("Export.Failed", Regard.Core.UserMessages.Describe(ex)));
        }
    }

    private void OpenExport_Click(object sender, RoutedEventArgs e)
    {
        if (_lastExport is null) return;
        try { Pickers.Open(_lastExport); }
        catch (Exception ex) { ShowError(Regard.Core.UserMessages.Describe(ex)); }
    }
}
