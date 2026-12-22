using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>
/// "Anruf notieren": the compact dialog of the quick action. A history entry of type Anruf with the time of now; the only thing to type is the
/// result (first line = subject, the rest = details). An empty result is allowed: the entry is then called just "Anruf".
/// </summary>
public sealed partial class QuickCallViewModel : ObservableObject
{
    public const int MaxSubjectLength = 120;

    private readonly HistoryService _history;
    private readonly TimeProvider _time;
    private long _contactId;

    public QuickCallViewModel(HistoryService history, TimeProvider? time = null)
    {
        _history = history;
        _time = time ?? TimeProvider.System;
    }

    [ObservableProperty] private string _contactTitle = "";
    [ObservableProperty] private string _result = "";
    [ObservableProperty] private DateTimeOffset _occurredAt;
    [ObservableProperty] private string? _error;

    public bool HasError => Error is not null;
    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));

    public string Type => HistoryTypes.Call;
    public string DialogTitle => L10n.Format("Quick.CallTitle", ContactTitle);
    public string TimeText => OccurredAt.ToString("d", L10n.Culture) + " " + OccurredAt.ToString("t", L10n.Culture);

    public void Initialize(long contactId, string contactTitle)
    {
        _contactId = contactId;
        ContactTitle = contactTitle;
        Result = "";
        Error = null;
        OccurredAt = _time.GetLocalNow();
        OnPropertyChanged(nameof(DialogTitle));
        OnPropertyChanged(nameof(TimeText));
    }

    /// <summary>The history entry that <see cref="SaveAsync"/> writes.</summary>
    public HistoryEntry BuildEntry()
    {
        var text = (Result ?? "").Trim();
        var lines = text.Split('\n', 2);
        var first = lines[0].Trim();
        var subject = first.Length == 0 ? L10n.Get("Quick.CallDefaultSubject") : first;
        string? details = null;
        if (subject.Length > MaxSubjectLength)
        {
            details = text;
            subject = subject[..(MaxSubjectLength - 1)].TrimEnd() + "…";
        }
        else if (lines.Length > 1 && lines[1].Trim().Length > 0)
        {
            details = lines[1].Trim();
        }
        return new HistoryEntry { ContactId = _contactId, Type = Type, OccurredAt = OccurredAt, Subject = subject, Details = details };
    }

    public async Task<bool> SaveAsync()
    {
        if (_contactId == 0) return false;
        try
        {
            await _history.AddAsync(BuildEntry());
            ActivityChanges.Raise();
            return true;
        }
        catch (Exception ex)
        {
            Error = Regard.Core.UserMessages.Describe(ex);
            return false;
        }
    }
}
