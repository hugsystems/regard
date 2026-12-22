using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>Editor of one history entry (new or existing): type, date, subject, details and attachments.</summary>
public sealed partial class HistoryEntryEditorViewModel : ObservableObject
{
    private readonly HistoryService _history;
    private readonly AttachmentService _attachments;
    private readonly TimeProvider _time;
    private HistoryEntry? _original;
    private long _contactId;

    public HistoryEntryEditorViewModel(HistoryService history, AttachmentService attachments, TimeProvider? time = null)
    {
        _history = history;
        _attachments = attachments;
        _time = time ?? TimeProvider.System;
    }

    public IReadOnlyList<Choice> TypeChoices { get; } = Choices.HistoryTypes();
    public AttachmentListEditor Attachments { get; } = new();
    public bool IsEdit => _original != null;
    public string DialogTitle => L10n.Get(IsEdit ? "History.Editor.TitleEdit" : "History.Editor.TitleNew");

    [ObservableProperty] private string _type = HistoryTypes.Note;
    [ObservableProperty] private DateTime _date;
    [ObservableProperty] private TimeSpan _entryTime;
    [ObservableProperty] private string _subject = "";
    [ObservableProperty] private string _details = "";
    [ObservableProperty] private string _error = "";

    public bool HasError => Error.Length > 0;
    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    public void InitializeNew(long contactId, IEnumerable<string>? files = null)
    {
        _original = null;
        _contactId = contactId;
        var now = _time.GetLocalNow().DateTime;
        Type = HistoryTypes.Note;
        Date = now.Date;
        EntryTime = new TimeSpan(now.Hour, now.Minute, 0);
        Subject = Details = "";
        Attachments.LoadExisting([]);
        if (files != null) Attachments.AddFiles(files);
        Error = "";
        OnPropertyChanged(nameof(IsEdit));
        OnPropertyChanged(nameof(DialogTitle));
    }

    public async Task<bool> InitializeEditAsync(long historyId)
    {
        var e = await _history.GetAsync(historyId);
        if (e == null) return false;
        _original = e;
        _contactId = e.ContactId;
        Type = e.Type;
        Date = e.OccurredAt.Date;
        EntryTime = new TimeSpan(e.OccurredAt.Hour, e.OccurredAt.Minute, 0);
        Subject = e.Subject;
        Details = e.Details ?? "";
        Attachments.LoadExisting(await _attachments.ListAsync(OwnerTypes.History, historyId));
        Error = "";
        OnPropertyChanged(nameof(IsEdit));
        OnPropertyChanged(nameof(DialogTitle));
        return true;
    }

    public async Task<bool> SaveAsync()
    {
        if (string.IsNullOrWhiteSpace(Subject))
        {
            Error = L10n.Get("History.Error.Subject");
            return false;
        }
        Error = "";
        var local = DateTime.SpecifyKind(Date.Date + EntryTime, DateTimeKind.Unspecified);
        var occurred = new DateTimeOffset(local, _time.LocalTimeZone.GetUtcOffset(local));
        var entry = _original ?? new HistoryEntry { ContactId = _contactId };
        entry.Type = Type;
        entry.OccurredAt = occurred;
        entry.Subject = Subject.Trim();
        entry.Details = Details;
        if (IsEdit) await _history.UpdateAsync(entry);
        else
        {
            await _history.AddAsync(entry);
            _original = entry;
        }
        await Attachments.ApplyAsync(_attachments, OwnerTypes.History, entry.Id);
        ActivityChanges.Raise();
        return true;
    }
}
