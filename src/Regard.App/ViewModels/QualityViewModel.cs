using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core.Quality;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>One kind of issue with its count; a click filters the issue list to this kind (the selected state is shown on the chip).</summary>
public sealed partial class IssueKindRow : ObservableObject
{
    public IssueKindRow(QualityIssueKind kind, int count)
    {
        Kind = kind;
        Count = count;
    }

    public QualityIssueKind Kind { get; }
    public int Count { get; }
    public string Label => L10n.Get("Quality.Kind." + Kind);
    public string ChipText => $"{Label} ({Count})";
    [ObservableProperty] private bool _isSelected;
}

/// <summary>
/// One row of the issue lists: name, what is wrong (plain words), company and phone, "Ignorieren", "Öffnen". The second line under the kind only
/// carries what the kind does not say already ("Telefonnummer „123“ ist nicht plausibel", "Adresse ohne PLZ", "seit 03.2019").
/// </summary>
public sealed record IssueRow(long ContactId, string DisplayName, QualityIssueKind Kind, string KindLabel, string Detail, string? Company, string? Phone,
    int Weight, bool Ignored, bool IsCareHint)
{
    /// <summary>"Firma X · 0761 123456", only what exists and is not already the name; "–" when nothing.</summary>
    public string ContactInfo
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Company) && !string.Equals(Company, DisplayName, StringComparison.OrdinalIgnoreCase)) parts.Add(Company!);
            if (!string.IsNullOrWhiteSpace(Phone)) parts.Add(Phone!);
            return parts.Count == 0 ? "–" : string.Join(" · ", parts);
        }
    }

    /// <summary>For these kinds the core detail only repeats the kind ("Keine E-Mail-Adresse" under "E-Mail fehlt"): it is not shown again.</summary>
    private static bool Repeats(QualityIssueKind kind) => kind is QualityIssueKind.MissingFirstName or QualityIssueKind.MissingLastNameAndCompany
        or QualityIssueKind.MissingPhone or QualityIssueKind.MissingEmail or QualityIssueKind.MissingAddress or QualityIssueKind.NoStatus;

    /// <summary>The detail when it tells more than the kind; empty otherwise.</summary>
    public string ExtraDetail => IsCareHint || !Repeats(Kind) && !string.Equals(Detail, KindLabel, StringComparison.OrdinalIgnoreCase) ? Detail : "";

    /// <summary>Second line under the kind (empty: not shown).</summary>
    public string SubText => ExtraDetail;

    public bool HasSubText => SubText.Length > 0;

    public double RowOpacity => Ignored ? 0.6 : 1.0;

    /// <summary>Severity in words ("falsch", "unvollständig", "Schönheitsfehler"); not shown in the list, only for sorting and tests.</summary>
    public string SeverityLabel => IsCareHint ? "" : L10n.Get("Quality.Severity." + Weight);

    /// <summary>"Kontakt öffnen: Firma X" - the name of the button for the screen reader.</summary>
    public string OpenName => L10n.Get("Quality.OpenContact") + ": " + DisplayName;

    public string IgnoreName => (Ignored ? L10n.Get("Quality.Unignore") : L10n.Get("Quality.Ignore")) + ": " + KindLabel + ", " + DisplayName;
    public string IgnoreText => Ignored ? L10n.Get("Quality.Unignore") : L10n.Get("Quality.Ignore");

    /// <summary>What "Ignorieren" does, in a tooltip: only this hint at this contact, nothing else.</summary>
    public string IgnoreTip => L10n.Get(Ignored ? "Quality.UnignoreTip" : "Quality.IgnoreTip");

    /// <summary>The kind line: the label, with " (ignoriert)" for ignored issues.</summary>
    public string KindText => Ignored ? KindLabel + " " + L10n.Get("Quality.IgnoredSuffix") : KindLabel;

    /// <summary>The whole row as a screen reader says it.</summary>
    public string RowName => string.Join(", ", new[] { DisplayName, KindText, ExtraDetail, ContactInfo == "–" ? "" : ContactInfo }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

/// <summary>A group of possible duplicates with the contact names (labels) and the rule that linked them, said in plain words.</summary>
public sealed record DuplicateRow(string Reason, int Confidence, IReadOnlyList<ContactLabel> Contacts, bool Ignored = false)
{
    /// <summary>"sehr wahrscheinlich", "wahrscheinlich" or "möglich" instead of a percentage nobody can interpret.</summary>
    public static string ConfidenceWords(int confidence) =>
        L10n.Get(confidence >= 85 ? "Quality.Confidence.High" : confidence >= 65 ? "Quality.Confidence.Medium" : "Quality.Confidence.Low");

    public string ConfidenceText => ConfidenceWords(Confidence);

    /// <summary>"Anna Maier" for "Maier, Anna"; a company name stays as it is.</summary>
    public static string NaturalName(string displayName)
    {
        var comma = displayName.IndexOf(", ", StringComparison.Ordinal);
        return comma > 0 && comma == displayName.LastIndexOf(", ", StringComparison.Ordinal)
            ? displayName[(comma + 2)..].Trim() + " " + displayName[..comma].Trim()
            : displayName;
    }

    /// <summary>"Anna Maier und Anna Meier"; with more than three contacts "Anna Maier, Anna Meier und 2 weitere".</summary>
    public string Names
    {
        get
        {
            var names = Contacts.Select(c => NaturalName(c.DisplayName)).ToList();
            if (names.Count <= 1) return string.Join("", names);
            if (names.Count <= 3) return string.Join(", ", names.Take(names.Count - 1)) + L10n.Get("Quality.And") + names[^1];
            return string.Join(", ", names.Take(2)) + " " + L10n.Format("Quality.MoreContacts", names.Count - 2);
        }
    }

    /// <summary>"Gleiche E-Mail-Adresse bei Anna Maier und Anna Meier".</summary>
    public string Header
    {
        get
        {
            var parts = Reason.Split(" + ", StringSplitOptions.RemoveEmptyEntries);
            var reason = parts.Length == 0 ? Reason : parts[0] + string.Concat(parts.Skip(1).Select(p => L10n.Get("Quality.And") + char.ToLowerInvariant(p[0]) + p[1..]));
            return L10n.Format("Quality.DuplicateHeader", reason, Names);
        }
    }

    /// <summary>"Gruppe ignorieren" / "Wieder anzeigen" and what it does (tooltip).</summary>
    public string IgnoreText => L10n.Get(Ignored ? "Quality.GroupUnignore" : "Quality.GroupIgnore");
    public string IgnoreTip => L10n.Get(Ignored ? "Quality.GroupUnignoreTip" : "Quality.GroupIgnoreTip");
    public string IgnoreName => IgnoreText + ": " + Names;
    public double RowOpacity => Ignored ? 0.6 : 1.0;

    /// <summary>"Doppelt? sehr wahrscheinlich".</summary>
    public string ConfidenceLine => L10n.Format("Quality.ConfidenceLine", ConfidenceText);

    public IReadOnlyList<long> Ids => Contacts.Select(c => c.Id).ToList();
}

/// <summary>
/// The "Datenpflege" page. <b>Datenqualität</b> (missing/invalid values) decides the score and has its own list with "Ignorieren";
/// <b>Pflegehinweise</b> (no history for years, overdue appointment) are listed separately and do not count; plus the duplicate groups.
/// Only reads (and ignores); merging is <see cref="MergeViewModel"/>.
/// </summary>
public sealed partial class QualityViewModel : ObservableObject
{
    /// <summary>A list shows at most this many rows (a kind filter narrows it down); the page says so.</summary>
    public const int MaxIssueRows = 400;

    private readonly DataQualityService _quality;
    private readonly ContactFileService _labels;
    private readonly TimeProvider _time;
    private QualityReport? _report;
    private (long ContactId, QualityIssueKind Kind)? _lastIgnored;
    private IReadOnlyList<long>? _lastIgnoredGroup;

    public QualityViewModel(DataQualityService quality, ContactFileService labels, TimeProvider? time = null)
    {
        _quality = quality;
        _labels = labels;
        _time = time ?? TimeProvider.System;
    }

    public ObservableCollection<IssueKindRow> Kinds { get; } = new();
    public ObservableCollection<IssueKindRow> CareKinds { get; } = new();
    public ObservableCollection<IssueRow> Issues { get; } = new();
    public ObservableCollection<IssueRow> CareHints { get; } = new();
    public ObservableCollection<DuplicateRow> Duplicates { get; } = new();

    [ObservableProperty] private bool _loaded;
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private int _score;
    [ObservableProperty] private int _contactCount;
    [ObservableProperty] private int _contactsWithIssues;
    [ObservableProperty] private int _contactsWithCareHints;
    [ObservableProperty] private int _issueTotal;
    [ObservableProperty] private int _careTotal;
    [ObservableProperty] private int _ignoredCount;
    [ObservableProperty] private int _ignoredGroupCount;
    [ObservableProperty] private string _scoreText = "";
    [ObservableProperty] private string _scoreMeaning = "";
    [ObservableProperty] private string _summaryText = "";
    [ObservableProperty] private string _careSummaryText = "";
    [ObservableProperty] private string _issueLimitText = "";
    [ObservableProperty] private string _careLimitText = "";
    [ObservableProperty] private string _checkedText = "";
    [ObservableProperty] private string? _error;
    [ObservableProperty] private bool _showIgnored;
    [ObservableProperty] private bool _allSelected = true;
    [ObservableProperty] private bool _careAllSelected = true;
    [ObservableProperty] private string? _undoMessage;

    public bool NoContacts => Loaded && ContactCount == 0;
    public bool HasIssues => Issues.Count > 0;
    public bool NoIssues => Loaded && ContactCount > 0 && Issues.Count == 0;
    public bool HasCareHints => CareHints.Count > 0;
    public bool NoCareHints => Loaded && ContactCount > 0 && CareHints.Count == 0;
    public bool HasDuplicates => Duplicates.Count > 0;
    public bool NoDuplicates => Loaded && Duplicates.Count == 0;
    public bool HasIssueLimit => IssueLimitText.Length > 0;
    public bool HasCareLimit => CareLimitText.Length > 0;
    public bool HasError => Error is not null;
    public bool HasUndo => UndoMessage is not null;
    public bool HasIgnored => IgnoredCount > 0;
    public bool HasIgnoredGroups => IgnoredGroupCount > 0;
    public string IgnoredGroupsText => L10n.Format("Quality.IgnoredGroupCount", IgnoredGroupCount);
    public string DuplicatesTabText => L10n.Format("Quality.TabDuplicates", Duplicates.Count);
    public string IssuesTabText => L10n.Format("Quality.TabIssues", IssueTotal);
    public string CareTabText => L10n.Format("Quality.TabCare", CareTotal);
    public string IgnoredText => L10n.Format("Quality.IgnoredCount", IgnoredCount);

    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));
    partial void OnIssueLimitTextChanged(string value) => OnPropertyChanged(nameof(HasIssueLimit));
    partial void OnCareLimitTextChanged(string value) => OnPropertyChanged(nameof(HasCareLimit));
    partial void OnUndoMessageChanged(string? value) => OnPropertyChanged(nameof(HasUndo));
    partial void OnIgnoredCountChanged(int value) { OnPropertyChanged(nameof(HasIgnored)); OnPropertyChanged(nameof(IgnoredText)); }
    partial void OnIgnoredGroupCountChanged(int value) { OnPropertyChanged(nameof(HasIgnoredGroups)); OnPropertyChanged(nameof(IgnoredGroupsText)); }

    /// <summary>Score 0..100 in words.</summary>
    public static string MeaningOf(int score) => QualityKinds.BandOf(score) switch
    {
        QualityBand.VeryGood => L10n.Get("Quality.Score.VeryGood"),
        QualityBand.Good => L10n.Get("Quality.Score.Good"),
        QualityBand.Fair => L10n.Get("Quality.Score.Fair"),
        _ => L10n.Get("Quality.Score.Poor"),
    };

    /// <summary>"So entsteht der Wert": the rule in plain words, with the weights, the bands and the numbers of this check.</summary>
    public string ScoreExplanation => L10n.Format("Quality.ScoreExplanation", ContactCount, ContactsWithIssues);

    /// <summary>"Zuletzt geprüft: 14:32" (today) or with the date.</summary>
    public static string CheckedAtText(DateTimeOffset checkedAt, DateTimeOffset now) =>
        L10n.Format("Quality.CheckedAt", checkedAt.Date == now.Date
            ? checkedAt.ToString("t", L10n.Culture)
            : checkedAt.ToString("d", L10n.Culture) + " " + checkedAt.ToString("t", L10n.Culture));

    public async Task LoadAsync(CancellationToken ct = default)
    {
        Busy = true;
        try
        {
            var report = await _quality.AnalyzeAsync(ShowIgnored, ct);
            var groups = await _quality.FindDuplicatesAsync(ShowIgnored, ct);
            var ignoredGroups = await _quality.ListIgnoredDuplicateGroupsAsync(ct);
            var labels = await _labels.GetLabelsAsync(groups.SelectMany(g => g.ContactIds), ct);
            _report = report;

            Score = report.Score;
            ContactCount = report.ContactCount;
            ContactsWithIssues = report.ContactsWithIssues;
            ContactsWithCareHints = report.ContactsWithCareHints;
            IgnoredCount = report.IgnoredCount;
            IgnoredGroupCount = ignoredGroups.Count;
            IssueTotal = report.Counts.Where(c => QualityKinds.CategoryOf(c.Key) == QualityCategory.DataQuality).Sum(c => c.Value);
            CareTotal = report.Counts.Where(c => QualityKinds.CategoryOf(c.Key) == QualityCategory.CareHint).Sum(c => c.Value);
            ScoreText = L10n.Format("Quality.ScoreText", report.Score);
            ScoreMeaning = MeaningOf(report.Score);
            SummaryText = report.ContactCount == 0
                ? L10n.Get("Quality.NoContacts")
                : L10n.Format("Quality.Summary", report.ContactsWithIssues, report.ContactCount);
            CareSummaryText = L10n.Format("Quality.CareSummary", report.ContactsWithCareHints);
            CheckedText = CheckedAtText(report.CheckedAt ?? _time.GetLocalNow(), _time.GetLocalNow());

            FillKinds(Kinds, report, QualityCategory.DataQuality);
            FillKinds(CareKinds, report, QualityCategory.CareHint);
            AllSelected = !Kinds.Any(k => k.IsSelected);
            CareAllSelected = !CareKinds.Any(k => k.IsSelected);

            Duplicates.Clear();
            foreach (var g in groups)
            {
                var contacts = g.ContactIds.Select(id => labels.TryGetValue(id, out var l) ? l : new ContactLabel(id, "#" + id, null)).ToList();
                Duplicates.Add(new DuplicateRow(g.Reason, g.Confidence, contacts, g.Ignored));
            }

            Loaded = true;
            Error = null;
            ApplyFilter();
            foreach (var p in new[] { nameof(NoContacts), nameof(NoIssues), nameof(NoCareHints), nameof(HasDuplicates), nameof(NoDuplicates), nameof(DuplicatesTabText),
                nameof(IssuesTabText), nameof(CareTabText), nameof(ScoreExplanation) })
                OnPropertyChanged(p);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Error = Regard.Core.UserMessages.Describe(ex);
        }
        finally { Busy = false; }
    }

    private static void FillKinds(ObservableCollection<IssueKindRow> target, QualityReport report, QualityCategory category)
    {
        var previous = target.FirstOrDefault(k => k.IsSelected)?.Kind;
        target.Clear();
        foreach (var kind in Enum.GetValues<QualityIssueKind>().Where(k => QualityKinds.CategoryOf(k) == category))
        {
            var count = report.Counts.TryGetValue(kind, out var c) ? c : 0;
            if (count == 0) continue;
            target.Add(new IssueKindRow(kind, count) { IsSelected = kind == previous });
        }
    }

    /// <summary>Clicking a kind shows only its issues; clicking the selected kind again (or "Alle") shows all.</summary>
    public void ToggleKind(IssueKindRow row) => Toggle(Kinds, row);

    public void ToggleCareKind(IssueKindRow row) => Toggle(CareKinds, row);

    public void SelectAll() => Toggle(Kinds, null);

    public void SelectAllCare() => Toggle(CareKinds, null);

    private void Toggle(ObservableCollection<IssueKindRow> kinds, IssueKindRow? row)
    {
        var select = row != null && !row.IsSelected;
        foreach (var k in kinds) k.IsSelected = false;
        if (row != null) row.IsSelected = select;
        if (ReferenceEquals(kinds, Kinds)) AllSelected = !select; else CareAllSelected = !select;
        ApplyFilter();
    }

    private IssueRow ToRow(QualityIssue i) =>
        new(i.ContactId, i.DisplayName, i.Kind, L10n.Get("Quality.Kind." + i.Kind), i.Detail, i.Company, i.Phone, i.Weight, i.Ignored,
            i.Category == QualityCategory.CareHint);

    /// <summary>Sorted by severity (wrong, incomplete, cosmetic), then by name.</summary>
    public void ApplyFilter()
    {
        Issues.Clear();
        CareHints.Clear();
        if (_report is null) return;

        var kind = Kinds.FirstOrDefault(k => k.IsSelected)?.Kind;
        var quality = _report.Issues.Where(i => i.Category == QualityCategory.DataQuality && (kind is null || i.Kind == kind))
            .OrderBy(i => i.Ignored).ThenByDescending(i => i.Weight).ThenBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Kind).ToList();
        foreach (var i in quality.Take(MaxIssueRows)) Issues.Add(ToRow(i));
        IssueLimitText = quality.Count > MaxIssueRows ? L10n.Format("Quality.IssueLimit", MaxIssueRows, quality.Count) : "";

        var careKind = CareKinds.FirstOrDefault(k => k.IsSelected)?.Kind;
        var care = _report.Issues.Where(i => i.Category == QualityCategory.CareHint && (careKind is null || i.Kind == careKind))
            .OrderBy(i => i.Ignored).ThenBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Kind).ToList();
        foreach (var i in care.Take(MaxIssueRows)) CareHints.Add(ToRow(i));
        CareLimitText = care.Count > MaxIssueRows ? L10n.Format("Quality.IssueLimit", MaxIssueRows, care.Count) : "";

        OnPropertyChanged(nameof(HasIssues));
        OnPropertyChanged(nameof(HasCareHints));
        OnPropertyChanged(nameof(NoIssues));
        OnPropertyChanged(nameof(NoCareHints));
    }

    partial void OnShowIgnoredChanged(bool value) => _ = LoadAsync();

    // ---------------------------------------------------------------- ignore (undoable)

    /// <summary>Marks this kind of issue at this contact as accepted; the page offers "Rückgängig".</summary>
    public async Task IgnoreAsync(IssueRow row)
    {
        try
        {
            await _quality.IgnoreAsync(row.ContactId, row.Kind);
            _lastIgnored = (row.ContactId, row.Kind);
            UndoMessage = L10n.Format("Quality.IgnoredMessage", row.KindLabel, row.DisplayName);
            await LoadAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Error = Regard.Core.UserMessages.Describe(ex); }
    }

    public async Task UnignoreAsync(IssueRow row)
    {
        try
        {
            await _quality.UnignoreAsync(row.ContactId, row.Kind);
            UndoMessage = null;
            await LoadAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Error = Regard.Core.UserMessages.Describe(ex); }
    }

    /// <summary>"Gruppe ignorieren": this group of possible duplicates is no longer listed (persisted by Core); the page offers "Rückgängig".</summary>
    public async Task IgnoreGroupAsync(DuplicateRow group)
    {
        try
        {
            await _quality.IgnoreDuplicateGroupAsync(group.Ids);
            _lastIgnored = null;
            _lastIgnoredGroup = group.Ids;
            UndoMessage = L10n.Format("Quality.GroupIgnoredMessage", group.Names);
            await LoadAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Error = Regard.Core.UserMessages.Describe(ex); }
    }

    /// <summary>"Wieder anzeigen" at an ignored group.</summary>
    public async Task UnignoreGroupAsync(DuplicateRow group)
    {
        try
        {
            await _quality.UnignoreDuplicateGroupAsync(group.Ids);
            UndoMessage = null;
            await LoadAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Error = Regard.Core.UserMessages.Describe(ex); }
    }

    /// <summary>"Rückgängig" after ignoring (a hint or a group).</summary>
    public async Task UndoIgnoreAsync()
    {
        var hint = _lastIgnored;
        var group = _lastIgnoredGroup;
        _lastIgnored = null;
        _lastIgnoredGroup = null;
        UndoMessage = null;
        if (hint is { } last) await _quality.UnignoreAsync(last.ContactId, last.Kind);
        else if (group is not null) await _quality.UnignoreDuplicateGroupAsync(group);
        else return;
        await LoadAsync();
    }

    public void DismissUndo()
    {
        UndoMessage = null;
        _lastIgnored = null;
        _lastIgnoredGroup = null;
    }
}
