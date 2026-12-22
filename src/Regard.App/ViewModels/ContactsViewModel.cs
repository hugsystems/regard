using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core;
using Regard.Core.Export;
using Regard.Core.Models;
using Regard.Core.Search;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

public enum ListEmptyKind { None, NoContacts, NoMatches, TrashEmpty }

/// <summary>One status filter chip above the list. Selected = the list only shows contacts with this status (chips are OR-combined).</summary>
public sealed partial class StatusChip : ObservableObject
{
    public StatusChip(Status status) { Status = status; }
    public Status Status { get; }
    public string Code => Status.Code;
    public string Label => Status.DisplayLabel;
    [ObservableProperty] private bool _isSelected;

    /// <summary>How many contacts of the current search (text and conditions, not the status chips) have this status.</summary>
    [ObservableProperty] private int _count;

    /// <summary>"Anwender (232)": label and count on the chip.</summary>
    public string ChipText => $"{Label} ({Count})";

    partial void OnCountChanged(int value) => OnPropertyChanged(nameof(ChipText));
}

/// <summary>A structured filter condition shown as a removable chip ("PLZ beginnt mit 777").</summary>
public sealed record ConditionChip(ContactCondition Condition)
{
    public string Text => ContactFilterText.Describe(Condition);
}

/// <summary>German texts for field and operator names of the filter UI.</summary>
public static class ContactFilterText
{
    public static readonly ContactField[] Fields =
        [ContactField.Plz, ContactField.Name, ContactField.Firma, ContactField.Ort, ContactField.Status, ContactField.Telefon, ContactField.Email, ContactField.Schlagwort];

    public static readonly ConditionOperator[] Operators =
        [ConditionOperator.BeginsWith, ConditionOperator.Contains, ConditionOperator.Equals, ConditionOperator.IsEmpty];

    public static string FieldName(ContactField f) => L10n.Get("Filter.Field." + f);

    public static string OperatorName(ConditionOperator o) => L10n.Get("Filter.Op." + o);

    public static string Describe(ContactCondition c) =>
        c.Operator == ConditionOperator.IsEmpty
            ? FieldName(c.Field) + " " + OperatorName(c.Operator)
            : FieldName(c.Field) + " " + OperatorName(c.Operator) + " " + c.Value.Trim();
}

/// <summary>One option of the column selection in the export dialog.</summary>
public sealed partial class ExportColumnOption : ObservableObject
{
    public ExportColumnOption(ExportColumn column) { Column = column; _isSelected = true; }
    public ExportColumn Column { get; }
    public string Label => ExcelExporter.Header(Column);
    [ObservableProperty] private bool _isSelected;
}

public sealed record OverviewValue(string Text, string? Hint = null, string? MailAddress = null)
{
    public bool HasHint => !string.IsNullOrEmpty(Hint);

    /// <summary>An email address: the row gets a button "Write email".</summary>
    public bool HasMail => !string.IsNullOrEmpty(MailAddress);
}

public sealed record OverviewLine(string Label, IReadOnlyList<OverviewValue> Values);

/// <summary>
/// The contact list page: quick search (debounced), status chips, structured conditions, sort, saved searches, selection with the overview,
/// delete with undo, the recycle bin and the export. Everything goes through Regard.Core services.
/// </summary>
public sealed partial class ContactsViewModel : ObservableObject
{
    private readonly ContactSearch _search;
    private readonly ContactService _contacts;
    private readonly StatusService _statuses;
    private readonly SavedSearchService _saved;
    private readonly ContactExportService _export;
    private readonly TimeSpan _debounce;
    private int _allCount;
    private int _refreshRequest;
    private int _detailRequest;
    private CancellationTokenSource? _debounceCts;
    private bool _initialized;

    public ContactsViewModel(ContactSearch search, ContactService contacts, StatusService statuses, SavedSearchService saved,
        ContactExportService export, TimeSpan? debounce = null)
    {
        _search = search;
        _contacts = contacts;
        _statuses = statuses;
        _saved = saved;
        _export = export;
        _debounce = debounce ?? TimeSpan.FromMilliseconds(200);
        foreach (var column in Enum.GetValues<ExportColumn>()) ExportColumns.Add(new ExportColumnOption(column));
        // "Zuletzt erreicht" and "Letztes Ergebnis" change when an appointment is completed or history is edited elsewhere.
        ActivityChanges.Changed += () => _ = RefreshAsync();
    }

    public ObservableCollection<StatusChip> Chips { get; } = new();
    public ObservableCollection<ConditionChip> Conditions { get; } = new();
    public ObservableCollection<SavedSearch> SavedSearches { get; } = new();
    public ObservableCollection<OverviewLine> OverviewLines { get; } = new();
    public ObservableCollection<ExportColumnOption> ExportColumns { get; } = new();
    public IReadOnlyList<Status> Statuses { get; private set; } = [];

    [ObservableProperty] private IReadOnlyList<ContactListRow> _rows = [];
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private ContactSortColumn _sortColumn = ContactSortColumn.Company;
    [ObservableProperty] private bool _sortDescending;
    [ObservableProperty] private ContactListRow? _selected;
    [ObservableProperty] private Contact? _detail;
    [ObservableProperty] private string _countText = "";
    [ObservableProperty] private bool _showDeleted;
    [ObservableProperty] private string? _error;

    /// <summary>The contact deleted last, offered for "Rückgängig" in the info bar.</summary>
    [ObservableProperty] private string? _undoMessage;
    private long? _undoId;

    public bool HasSelection => Selected is not null;
    public bool HasNoSelection => Selected is null;
    public bool HasUndo => UndoMessage is not null;
    public bool HasConditions => Conditions.Count > 0;
    public bool HasFilters => Conditions.Count > 0 || Chips.Any(c => c.IsSelected) || !string.IsNullOrWhiteSpace(SearchText);
    public bool CanEditSelected => Selected is not null && !ShowDeleted;

    /// <summary>Raised after every list refresh (the page re-selects, updates enabled states, ...).</summary>
    public event EventHandler? RowsChanged;

    // ------------------------------------------------------------------ loading

    public async Task InitializeAsync()
    {
        if (!_initialized)
        {
            _initialized = true;
            await LoadStatusesAsync();
            await LoadSavedSearchesAsync();
        }
        else if (_statusVersion != StatusChanges.Version)
        {
            await LoadStatusesAsync(); // statuses were added, renamed, recolored or deleted on the settings page
        }
        await RefreshAsync();
    }

    private int _statusVersion = StatusChanges.Version;

    private async Task LoadStatusesAsync()
    {
        _statusVersion = StatusChanges.Version;
        var selected = Chips.Where(c => c.IsSelected).Select(c => c.Code).ToHashSet(StringComparer.Ordinal);
        Statuses = await _statuses.ListAsync();
        foreach (var chip in Chips) chip.PropertyChanged -= OnChipChanged;
        Chips.Clear();
        foreach (var s in Statuses)
        {
            var chip = new StatusChip(s) { IsSelected = selected.Contains(s.Code) };
            chip.PropertyChanged += OnChipChanged;
            Chips.Add(chip);
        }
    }

    private void OnChipChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(StatusChip.IsSelected)) return;
        OnPropertyChanged(nameof(AllStatusSelected));
        _ = RefreshAsync();
    }

    partial void OnSearchTextChanged(string value) => _ = DebouncedRefreshAsync();
    partial void OnSortColumnChanged(ContactSortColumn value) => _ = RefreshAsync();
    partial void OnSortDescendingChanged(bool value) => _ = RefreshAsync();

    partial void OnShowDeletedChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEditSelected));
        Selected = null;
        _ = RefreshAsync();
    }

    partial void OnSelectedChanged(ContactListRow? value)
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(HasNoSelection));
        OnPropertyChanged(nameof(CanEditSelected));
        _ = LoadDetailAsync(value);
    }

    partial void OnUndoMessageChanged(string? value) => OnPropertyChanged(nameof(HasUndo));

    private async Task DebouncedRefreshAsync()
    {
        _debounceCts?.Cancel();
        var cts = _debounceCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(_debounce, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await RefreshAsync();
    }

    /// <summary>The query the list currently shows (also what the export and "save search" use).</summary>
    public ContactQuery BuildQuery() => new()
    {
        QuickText = string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim(),
        StatusCodes = Chips.Where(c => c.IsSelected).Select(c => c.Code).ToList(),
        Conditions = Conditions.Select(c => c.Condition).ToList(),
        SortBy = SortColumn,
        Descending = SortDescending,
        DeletedOnly = ShowDeleted,
    };

    private Task _latestRefresh = Task.CompletedTask;

    /// <summary>
    /// Reloads the list. A call that a newer one superseded does not return before that newer refresh has finished: whoever awaits this
    /// (delete, purge, restore ...) always sees the final rows, never the state before the newest request.
    /// </summary>
    public async Task RefreshAsync()
    {
        Task mine;
        lock (_applyLock)
        {
            // Number and task are taken together: two threads (debounce, ActivityChanges event) never get the same number, and the newest
            // number always belongs to the task in _latestRefresh. RunRefreshAsync runs only up to its first await in here.
            var request = Interlocked.Increment(ref _refreshRequest);
            _latestRefresh = mine = RunRefreshAsync(request);
        }
        await mine;
        // A newer call replaced _latestRefresh while this one ran: wait for it (and for the one after it ...).
        Task latest;
        while (!ReferenceEquals(latest = _latestRefresh, mine))
        {
            mine = latest;
            await latest;
        }
    }

    /// <summary>
    /// Check-and-apply of a refresh happens under this lock: a refresh that passed the "still the newest" check cannot be overtaken by a newer
    /// one before it has put its rows in (that would let the older, stale rows replace the newer ones).
    /// </summary>
    private readonly object _applyLock = new();

    private async Task RunRefreshAsync(int request)
    {
        try
        {
            var query = BuildQuery();
            var rows = await _search.SearchAsync(query);
            long? selectedId;
            lock (_applyLock)
            {
                if (request != Volatile.Read(ref _refreshRequest)) return;   // a newer refresh is already running
                selectedId = Selected?.Id;
                Rows = rows;
                // Without a status chip the rows just loaded are the basis (instant); with one, the wider search runs beside the count of all contacts.
                if (query.StatusCodes.Count == 0) ApplyStatusCounts(rows);
            }
            var statusCounts = query.StatusCodes.Count == 0 ? Task.CompletedTask : UpdateStatusCountsAsync(query, request);
            var all = HasFilters ? CountAllAsync() : Task.FromResult(rows.Count);
            await statusCounts;   // part of the refresh: whoever awaits it sees the counts, too
            var allCount = await all;
            lock (_applyLock)
            {
                if (request != Volatile.Read(ref _refreshRequest)) return;
                _allCount = allCount;
                CountText = ShowDeleted
                    ? L10n.Format("Contacts.CountDeleted", rows.Count)
                    : HasFilters ? L10n.Format("Contacts.CountFiltered", rows.Count, _allCount) : L10n.Format("Contacts.Count", rows.Count);
                Error = null;
                UpdateEmptyState(rows.Count);
                // The list control drops its selection when the items change; put it back if the contact is still shown.
                var again = selectedId is { } id ? rows.FirstOrDefault(r => r.Id == id) : null;
                if (again is not null) Selected = again;
                else if (selectedId is not null) Selected = null;
                OnPropertyChanged(nameof(HasFilters));
                OnPropertyChanged(nameof(HasConditions));
                RowsChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            Error = Regard.Core.UserMessages.Describe(ex);
        }
    }

    // ------------------------------------------------------------------ status chips: "Alle" and the counts

    /// <summary>True while no status chip is selected ("Alle").</summary>
    public bool AllStatusSelected => !Chips.Any(c => c.IsSelected);

    /// <summary>"Alle (400)": the size of the current search without the status chips.</summary>
    [ObservableProperty] private string _allChipText = L10n.Format("Contacts.AllChip", 0);

    /// <summary>"Alle": takes every status chip off.</summary>
    public void SelectAllStatuses()
    {
        foreach (var chip in Chips.Where(c => c.IsSelected).ToList()) chip.IsSelected = false;
        OnPropertyChanged(nameof(AllStatusSelected));
    }

    /// <summary>Counts per status for the current text and conditions; the rows already shown serve when no status chip narrows them.</summary>
    private async Task UpdateStatusCountsAsync(ContactQuery query, int request)
    {
        try
        {
            var wide = new ContactQuery
            {
                QuickText = query.QuickText, Conditions = query.Conditions, SortBy = query.SortBy, Descending = query.Descending,
                DeletedOnly = query.DeletedOnly,
            };
            var basis = await _search.SearchAsync(wide);
            lock (_applyLock)
                if (request == Volatile.Read(ref _refreshRequest)) ApplyStatusCounts(basis);   // a newer refresh brings its own counts
        }
        catch (Exception) { /* the counts are decoration; the list itself reports errors */ }
    }

    private void ApplyStatusCounts(IReadOnlyList<ContactListRow> basis)
    {
        var counts = basis.GroupBy(r => r.StatusCode ?? "").ToDictionary(g => g.Key, g => g.Count());
        foreach (var chip in Chips) chip.Count = counts.TryGetValue(chip.Code, out var n) ? n : 0;
        AllChipText = L10n.Format("Contacts.AllChip", basis.Count);
        OnPropertyChanged(nameof(AllStatusSelected));
    }

    // ------------------------------------------------------------------ empty states

    /// <summary>Why the list is empty (None = it is not). The page shows a matching explanation with the next step.</summary>
    [ObservableProperty] private ListEmptyKind _emptyKind;
    [ObservableProperty] private string _emptyTitle = "";

    public bool IsNoContacts => EmptyKind == ListEmptyKind.NoContacts;
    public bool IsNoMatches => EmptyKind == ListEmptyKind.NoMatches;
    public bool HasEmptyState => EmptyKind != ListEmptyKind.None;

    partial void OnEmptyKindChanged(ListEmptyKind value)
    {
        OnPropertyChanged(nameof(IsNoContacts));
        OnPropertyChanged(nameof(IsNoMatches));
        OnPropertyChanged(nameof(HasEmptyState));
    }

    private void UpdateEmptyState(int count)
    {
        // The title is set before the kind: whoever reacts to the kind (UI, tests) must already see the matching title.
        if (count > 0) { EmptyTitle = ""; EmptyKind = ListEmptyKind.None; return; }
        if (ShowDeleted) { EmptyTitle = L10n.Get("Contacts.EmptyTrash"); EmptyKind = ListEmptyKind.TrashEmpty; return; }
        if (!HasFilters) { EmptyTitle = L10n.Get("Contacts.EmptyNone"); EmptyKind = ListEmptyKind.NoContacts; return; }
        EmptyTitle = DescribeFilters() is { Length: > 0 } what ? L10n.Format("Contacts.EmptyNoMatches", what) : L10n.Get("Contacts.EmptyNoMatchesFilters");
        EmptyKind = ListEmptyKind.NoMatches;
    }

    /// <summary>What the user searched for: the quick text, else the conditions ("PLZ beginnt mit 777").</summary>
    private string DescribeFilters()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(SearchText)) parts.Add(SearchText.Trim());
        parts.AddRange(Conditions.Select(c => c.Text));
        parts.AddRange(Chips.Where(c => c.IsSelected).Select(c => c.Label));
        return string.Join(", ", parts);
    }

    // The unfiltered total only changes when contacts are created, deleted or restored: not queried again on every keystroke.
    private int? _totalCache;
    private bool _totalCacheDeleted;

    private async Task<int> CountAllAsync()
    {
        if (_totalCache is { } cached && _totalCacheDeleted == ShowDeleted) return cached;
        var total = (await _search.SearchAsync(new ContactQuery { DeletedOnly = ShowDeleted })).Count;
        _totalCache = total;
        _totalCacheDeleted = ShowDeleted;
        return total;
    }

    private void InvalidateTotal() => _totalCache = null;

    private async Task LoadDetailAsync(ContactListRow? row)
    {
        var request = ++_detailRequest;
        if (row is null) { Detail = null; OverviewLines.Clear(); return; }
        Contact? contact;
        try { contact = await _contacts.GetAsync(row.Id); }
        catch (Exception ex) { Error = Regard.Core.UserMessages.Describe(ex); return; }
        if (request != _detailRequest) return;   // a newer selection is already loading
        Detail = contact;
        BuildOverview(contact, row);
    }

    private void BuildOverview(Contact? c, ContactListRow row)
    {
        OverviewLines.Clear();
        if (c is null) return;
        void Add(string key, params OverviewValue[] values)
        {
            var list = values.Where(v => !string.IsNullOrWhiteSpace(v.Text)).ToList();
            OverviewLines.Add(new OverviewLine(L10n.Get(key), list.Count > 0 ? list : [new OverviewValue(ContactFormat.Empty)]));
        }

        Add("Overview.Company", new OverviewValue(c.Company ?? ""));
        Add("Overview.Person", new OverviewValue(ContactFormat.PersonName(c)));
        Add("Overview.JobTitle", new OverviewValue(string.Join(", ", new[] { c.JobTitle, c.Department }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase))));
        Add("Overview.Address", c.Addresses.SelectMany(a => AddressValues(a)).ToArray());
        Add("Overview.Phone", c.Phones.Select(p => new OverviewValue(p.Number, p.DisplayKind)).ToArray());
        Add("Overview.Email", c.Emails.Select(e => new OverviewValue(e.Address, e.DisplayKind, e.Address)).ToArray());
        Add("Overview.Persons", c.ContactPersons.Select(PersonValue).ToArray());
        Add("Overview.Tags", new OverviewValue(string.Join(", ", c.Tags)));
        Add("Overview.ReferredBy", new OverviewValue(c.ReferredBy ?? ""));
        Add("Overview.LastReached", new OverviewValue(ContactFormat.Date(row.LastReached)));
        Add("Overview.LastResult", new OverviewValue(c.LastResult ?? ""));
    }

    private static IEnumerable<OverviewValue> AddressValues(Address a)
    {
        var first = true;
        foreach (var text in new[] { a.Street, ContactFormat.Line(a), Regard.Core.Labels.Country(a.Country) })
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            yield return new OverviewValue(text!, first ? a.DisplayKind : null);
            first = false;
        }
    }

    private static OverviewValue PersonValue(ContactPerson p)
    {
        var detail = string.Join(" · ", new[] { p.JobTitle, p.Phone, p.Email }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return new OverviewValue(string.IsNullOrEmpty(detail) ? p.Name : p.Name + " · " + detail);
    }

    // ------------------------------------------------------------------ sort and filter

    /// <summary>Click on a column header: same column flips the direction, another column sorts ascending.</summary>
    public void SortBy(ContactSortColumn column)
    {
        if (SortColumn == column) SortDescending = !SortDescending;
        else { SortDescending = false; SortColumn = column; }
    }

    public async Task AddConditionAsync(ContactField field, ConditionOperator op, string? value)
    {
        var text = (value ?? "").Trim();
        if (op != ConditionOperator.IsEmpty && text.Length == 0) return;   // nothing to filter by
        Conditions.Add(new ConditionChip(new ContactCondition(field, op, op == ConditionOperator.IsEmpty ? "" : text)));
        await RefreshAsync();
    }

    public async Task RemoveConditionAsync(ConditionChip chip)
    {
        if (Conditions.Remove(chip)) await RefreshAsync();
    }

    public void ClearFilters()
    {
        foreach (var c in Chips) c.PropertyChanged -= OnChipChanged;
        foreach (var c in Chips) c.IsSelected = false;
        foreach (var c in Chips) c.PropertyChanged += OnChipChanged;
        Conditions.Clear();
        _debounceCts?.Cancel();
        var textChanged = SearchText.Length > 0;
        SearchText = "";
        if (!textChanged) _ = RefreshAsync();
    }

    // ------------------------------------------------------------------ saved searches

    private async Task LoadSavedSearchesAsync()
    {
        SavedSearches.Clear();
        foreach (var s in await _saved.ListAsync()) SavedSearches.Add(s);
    }

    public async Task SaveCurrentSearchAsync(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        var query = BuildQuery();
        query.DeletedOnly = false;
        await _saved.SaveAsync(name, query);
        await LoadSavedSearchesAsync();
    }

    public async Task ApplySavedSearchAsync(SavedSearch search)
    {
        var q = search.Query;
        _debounceCts?.Cancel();
        foreach (var c in Chips) c.PropertyChanged -= OnChipChanged;
        foreach (var chip in Chips) chip.IsSelected = q.StatusCodes.Contains(chip.Code, StringComparer.Ordinal);
        foreach (var c in Chips) c.PropertyChanged += OnChipChanged;
        Conditions.Clear();
        foreach (var cond in q.Conditions) Conditions.Add(new ConditionChip(cond));
        // Setting these refreshes the list several times; only the last request wins.
        ShowDeleted = false;
        SortDescending = q.Descending;
        SortColumn = q.SortBy;
        SearchText = q.QuickText ?? "";
        await RefreshAsync();
    }

    public async Task DeleteSavedSearchAsync(SavedSearch search)
    {
        await _saved.DeleteAsync(search.Id);
        await LoadSavedSearchesAsync();
    }

    // ------------------------------------------------------------------ edit, delete, restore

    /// <summary>Soft delete the selected contact (recycle bin) and offer an undo.</summary>
    public async Task DeleteSelectedAsync()
    {
        if (Selected is not { } row || ShowDeleted) return;
        await _contacts.DeleteAsync(row.Id);
        InvalidateTotal();
        _undoId = row.Id;
        UndoMessage = L10n.Format("Contacts.Deleted", ContactFormat.Title(row));
        Selected = null;
        await RefreshAsync();
    }

    public async Task UndoDeleteAsync()
    {
        if (_undoId is not { } id) return;
        await _contacts.RestoreAsync(id);
        InvalidateTotal();
        DismissUndo();
        await RefreshAsync();
        SelectById(id);
    }

    public void DismissUndo()
    {
        _undoId = null;
        UndoMessage = null;
    }

    /// <summary>Recycle bin: bring the selected contact back.</summary>
    public async Task RestoreSelectedAsync()
    {
        if (Selected is not { } row || !ShowDeleted) return;
        await _contacts.RestoreAsync(row.Id);
        InvalidateTotal();
        Selected = null;
        await RefreshAsync();
    }

    /// <summary>Recycle bin: delete the selected contact for good (the page asked first). Core removes history, notes, activities linked only to it and unused files.</summary>
    public async Task PurgeSelectedAsync()
    {
        if (Selected is not { } row || !ShowDeleted) return;
        await _contacts.PurgeAsync(row.Id);
        InvalidateTotal();
        Selected = null;
        await RefreshAsync();
    }

    /// <summary>Recycle bin: delete every deleted contact for good (the page asked first). Returns how many were removed.</summary>
    public async Task<int> EmptyTrashAsync()
    {
        var count = await _contacts.PurgeAllDeletedAsync();
        InvalidateTotal();
        Selected = null;
        await RefreshAsync();
        return count;
    }

    /// <summary>Reload the list after the editor saved a contact and select that contact (also a new one).</summary>
    public async Task ReloadAfterEditAsync(long contactId)
    {
        // The list is filtered: a new contact may not match. Then the filters are cleared so the user sees what was saved.
        InvalidateTotal();
        await RefreshAsync();
        if (Rows.All(r => r.Id != contactId) && HasFilters)
        {
            ClearFilters();
            await RefreshAsync();
        }
        SelectById(contactId);
        await LoadDetailAsync(Selected);   // the contact may be selected already: reload its overview
    }

    public void SelectById(long id)
    {
        if (Rows.FirstOrDefault(r => r.Id == id) is { } row) Selected = row;
    }

    public Task<Contact?> LoadContactAsync(long id) => _contacts.GetAsync(id);

    // ------------------------------------------------------------------ export

    /// <summary>Exports the current list (filters and sort order as shown) with the selected columns. Returns the number of rows.</summary>
    public async Task<int> ExportAsync(string path)
    {
        var columns = ExportColumns.Where(c => c.IsSelected).Select(c => c.Column).ToList();
        if (columns.Count == 0) throw new InvalidOperationException(L10n.Get("Export.NoColumn"));
        return await _export.ExportAsync(BuildQuery(), columns, path);
    }

    public bool CanExport => ExportColumns.Any(c => c.IsSelected);
}
