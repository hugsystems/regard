using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>"Erledigen" dialog shared by calendar, task list and contact tab: result text, then ActivityService.CompleteAsync.</summary>
public sealed partial class ActivityCompleteViewModel : ObservableObject
{
    private readonly ActivityService _activities;

    public ActivityCompleteViewModel(ActivityService activities) => _activities = activities;

    public long ActivityId { get; private set; }
    [ObservableProperty] private string _subject = "";
    [ObservableProperty] private string _historyType = "";
    [ObservableProperty] private string _contactText = "";
    [ObservableProperty] private string _resultText = "";

    /// <summary>The history type Core creates for an activity type (call, meeting, otherwise "Aufgabe").</summary>
    public static string HistoryTypeFor(string activityType) => activityType switch
    {
        ActivityTypes.Call => HistoryTypes.Call,
        ActivityTypes.Meeting => HistoryTypes.Meeting,
        _ => HistoryTypes.Task,
    };

    public void Initialize(ActivityRow row)
    {
        ActivityId = row.Id;
        Subject = row.Subject;
        HistoryType = HistoryTypeFor(row.Type);
        ContactText = row.ContactText;
        ResultText = "";
    }

    public string InfoText => L10n.Format("Activity.Complete.Info", Labels.HistoryType(HistoryType));

    partial void OnHistoryTypeChanged(string value) => OnPropertyChanged(nameof(InfoText));

    public async Task CompleteAsync()
    {
        await _activities.CompleteAsync(ActivityId, ResultText);
        ActivityChanges.Raise();
    }
}
