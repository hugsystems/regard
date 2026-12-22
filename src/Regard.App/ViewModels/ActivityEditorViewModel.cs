using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Search;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>Editor of one appointment or task (new or existing): fields, linked contacts, attachments, validation and save through Core.</summary>
public sealed partial class ActivityEditorViewModel : ObservableObject
{
    private readonly ActivityService _activities;
    private readonly AttachmentService _attachments;
    private readonly ContactSearch _search;
    private readonly ContactFileService _lookup;
    private bool _initializing;
    private DateTime _lastStart;
    private Activity? _original;

    private readonly TimeProvider _time;

    public ActivityEditorViewModel(ActivityService activities, AttachmentService attachments, ContactSearch search, ContactFileService lookup,
        TimeProvider? time = null)
    {
        _activities = activities;
        _attachments = attachments;
        _search = search;
        _lookup = lookup;
        _time = time ?? TimeProvider.System;
    }

    public IReadOnlyList<Choice> TypeChoices { get; } = Choices.ActivityTypes();
    public IReadOnlyList<Choice> PriorityChoices { get; } = Choices.Priorities();
    public AttachmentListEditor Attachments { get; } = new();
    public ObservableCollection<ContactLabel> Contacts { get; } = new();

    public long Id => _original?.Id ?? 0;
    public bool IsEdit => _original != null;
    public bool IsDone => _original?.IsDone ?? false;
    public string DialogTitle => L10n.Get(IsEdit ? "Activity.Editor.TitleEdit" : "Activity.Editor.TitleNew");

    [ObservableProperty] private string _type = ActivityTypes.Meeting;
    [ObservableProperty] private string _subject = "";
    [ObservableProperty] private string _location = "";
    [ObservableProperty] private string _details = "";
    [ObservableProperty] private string _priority = Priorities.Normal;
    [ObservableProperty] private bool _allDay;
    [ObservableProperty] private DateTime _startDate;
    [ObservableProperty] private TimeSpan _startTime;
    [ObservableProperty] private DateTime _endDate;
    [ObservableProperty] private TimeSpan _endTime;
    [ObservableProperty] private string _error = "";

    public bool HasError => Error.Length > 0;
    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(HasError));

    private DateTime StartAt => StartDate.Date + StartTime;
    private DateTime EndAt => EndDate.Date + EndTime;

    partial void OnStartDateChanged(DateTime value) => KeepDuration();
    partial void OnStartTimeChanged(TimeSpan value) => KeepDuration();

    /// <summary>Moving the start moves the end by the same amount (the duration stays).</summary>
    private void KeepDuration()
    {
        if (_initializing) return;
        var start = StartAt;
        var shifted = EndAt + (start - _lastStart);
        _lastStart = start;
        _initializing = true;
        EndDate = shifted.Date;
        EndTime = shifted.TimeOfDay;
        _initializing = false;
    }

    /// <summary>New appointment starting at <paramref name="start"/> (one hour long) or an all-day item on that day.</summary>
    public void InitializeNew(DateTime start, bool allDay = false, IEnumerable<ContactLabel>? contacts = null, string type = ActivityTypes.Meeting)
    {
        _initializing = true;
        _original = null;
        Type = type;
        Subject = Location = Details = "";
        Priority = Priorities.Normal;
        AllDay = allDay;
        var s = allDay ? start.Date : start;
        var e = allDay ? start.Date : start.AddHours(1);
        StartDate = s.Date; StartTime = s.TimeOfDay;
        EndDate = e.Date; EndTime = allDay ? TimeSpan.Zero : e.TimeOfDay;
        _lastStart = StartAt;
        Contacts.Clear();
        foreach (var c in contacts ?? []) Contacts.Add(c);
        Attachments.LoadExisting([]);
        Error = "";
        _initializing = false;
        OnPropertyChanged(nameof(DialogTitle));
        OnPropertyChanged(nameof(IsEdit));
    }

    /// <summary>Loads an existing activity with its contacts and attachments. False when it does not exist anymore.</summary>
    public async Task<bool> InitializeEditAsync(long id)
    {
        var a = await _activities.GetAsync(id);
        if (a == null) return false;
        var labels = await _lookup.GetLabelsAsync(a.ContactIds);
        var files = await _attachments.ListAsync(OwnerTypes.Activity, id);

        _initializing = true;
        _original = a;
        Type = a.Type;
        Subject = a.Subject;
        Location = a.Location ?? "";
        Details = a.Details ?? "";
        Priority = a.Priority;
        AllDay = a.AllDay;
        var s = a.Start.DateTime;
        var e = a.End?.DateTime ?? s.AddHours(1);
        // The stored all-day end is exclusive (00:00 of the day after); the editor shows the last day itself.
        if (a.AllDay) e = Regard.Core.AllDay.LastDay(a.Start, a.End).ToDateTime(TimeOnly.MinValue);
        StartDate = s.Date; StartTime = a.AllDay ? TimeSpan.Zero : s.TimeOfDay;
        EndDate = e.Date; EndTime = a.AllDay ? TimeSpan.Zero : e.TimeOfDay;
        _lastStart = StartAt;
        Contacts.Clear();
        foreach (var cid in a.ContactIds.Where(labels.ContainsKey)) Contacts.Add(labels[cid]);
        Attachments.LoadExisting(files);
        Error = "";
        _initializing = false;
        OnPropertyChanged(nameof(DialogTitle));
        OnPropertyChanged(nameof(IsEdit));
        OnPropertyChanged(nameof(IsDone));
        return true;
    }

    /// <summary>Contacts matching the typed text (quick search), without the ones already linked.</summary>
    public async Task<List<ContactLabel>> SuggestContactsAsync(string text, int max = 8)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var rows = await _search.SearchAsync(new ContactQuery { QuickText = text.Trim() });
        var linked = Contacts.Select(c => c.Id).ToHashSet();
        return rows.Where(r => !linked.Contains(r.Id)).Take(max)
            .Select(r => new ContactLabel(r.Id, r.DisplayName, r.Company)).ToList();
    }

    public void AddContact(ContactLabel contact)
    {
        if (Contacts.All(c => c.Id != contact.Id)) Contacts.Add(contact);
    }

    public void RemoveContact(ContactLabel contact) => Contacts.Remove(contact);

    /// <summary>
    /// Builds the activity from the form. All-day items use the Core rule (<see cref="Regard.Core.AllDay.Range"/>: 00:00 of the first day
    /// to 00:00 after the last day). Throws <see cref="RegardValidationException"/> when the last day lies before the first day.
    /// </summary>
    public Activity BuildActivity()
    {
        var tz = _time.LocalTimeZone;
        DateTimeOffset At(DateTime d) => new(DateTime.SpecifyKind(d, DateTimeKind.Unspecified), tz.GetUtcOffset(d));
        var a = _original ?? new Activity();
        a.Type = Type;
        a.Subject = Subject.Trim();
        a.Location = Location;
        a.Details = Details;
        a.Priority = Priority;
        a.AllDay = AllDay;
        if (AllDay)
        {
            (a.Start, a.End) = Regard.Core.AllDay.Range(DateOnly.FromDateTime(StartDate), DateOnly.FromDateTime(EndDate), tz);
        }
        else
        {
            a.Start = At(StartAt);
            a.End = At(EndAt);
        }
        a.ContactIds = Contacts.Select(c => c.Id).ToList();
        return a;
    }

    /// <summary>
    /// Saves through <see cref="ActivityService"/>, which owns the rules (subject, end after start, linked contacts, ...), and applies the
    /// attachment changes. Returns false with the service's German message in <see cref="Error"/> when the input is refused.
    /// </summary>
    public async Task<bool> SaveAsync()
    {
        Error = "";
        try
        {
            var a = BuildActivity();
            if (IsEdit) await _activities.UpdateAsync(a);
            else
            {
                await _activities.CreateAsync(a);
                _original = a;
            }
            await Attachments.ApplyAsync(_attachments, OwnerTypes.Activity, a.Id);
            ActivityChanges.Raise();
            return true;
        }
        catch (RegardValidationException ex)
        {
            Error = Regard.Core.UserMessages.Describe(ex);
            return false;
        }
    }
}
