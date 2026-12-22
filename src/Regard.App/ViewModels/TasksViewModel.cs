using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core.Models;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

public sealed record TaskGroup(TaskBucket Bucket, string Title, IReadOnlyList<ActivityRow> Items)
{
    public string Header => Title + " (" + Items.Count + ")";
}

/// <summary>Open appointments and tasks in the buckets overdue, today, next 7 days and later (Core decides the buckets).</summary>
public sealed partial class TasksViewModel : ObservableObject
{
    private static readonly TaskBucket[] Buckets = { TaskBucket.Overdue, TaskBucket.Today, TaskBucket.Next7Days, TaskBucket.Later };

    private readonly ActivityService _activities;
    private readonly ContactFileService _lookup;
    private int _version;

    public TasksViewModel(ActivityService activities, ContactFileService lookup)
    {
        _activities = activities;
        _lookup = lookup;
    }

    public ObservableCollection<TaskGroup> Groups { get; } = new();
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private int _openCount;
    [ObservableProperty] private string _openText = "";

    public static string TitleOf(TaskBucket bucket) => L10n.Get("Tasks.Group." + bucket);

    public async Task InitializeAsync()
    {
        var version = ++_version;
        var groups = new List<TaskGroup>();
        foreach (var bucket in Buckets)
        {
            var found = await _activities.GetTasksAsync(bucket);
            if (found.Count == 0) continue;
            groups.Add(new TaskGroup(bucket, TitleOf(bucket), await ActivityRow.BuildAsync(found, _lookup)));
        }
        if (version != _version) return;

        Groups.Clear();
        foreach (var g in groups) Groups.Add(g);
        IsEmpty = Groups.Count == 0;
        OpenCount = groups.Sum(g => g.Items.Count);
        OpenText = L10n.Format("Tasks.OpenCount", OpenCount);
    }
}
