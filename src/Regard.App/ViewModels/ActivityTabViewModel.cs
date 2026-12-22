using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>"Termine" tab of a contact: open and completed activities linked to it.</summary>
public sealed partial class ActivityTabViewModel : ObservableObject
{
    private readonly ActivityService _activities;
    private readonly ContactFileService _lookup;
    private int _version;

    public ActivityTabViewModel(ActivityService activities, ContactFileService lookup)
    {
        _activities = activities;
        _lookup = lookup;
    }

    public long ContactId { get; private set; }
    public ObservableCollection<ActivityRow> Open { get; } = new();
    public ObservableCollection<ActivityRow> Done { get; } = new();

    [ObservableProperty] private bool _isEmpty = true;
    [ObservableProperty] private bool _hasOpen;
    [ObservableProperty] private bool _hasDone;

    public Task LoadAsync(long contactId)
    {
        ContactId = contactId;
        return ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        var version = ++_version;
        var rows = ContactId == 0
            ? new List<ActivityRow>()
            : await ActivityRow.BuildAsync(await _activities.GetForContactAsync(ContactId), _lookup);
        if (version != _version) return;

        Open.Clear();
        foreach (var r in rows.Where(r => !r.IsDone).OrderBy(r => r.Start).ThenBy(r => r.Id)) Open.Add(r);
        Done.Clear();
        foreach (var r in rows.Where(r => r.IsDone).OrderByDescending(r => r.Activity.DoneAt).ThenByDescending(r => r.Id)) Done.Add(r);
        HasOpen = Open.Count > 0;
        HasDone = Done.Count > 0;
        IsEmpty = rows.Count == 0;
    }
}
