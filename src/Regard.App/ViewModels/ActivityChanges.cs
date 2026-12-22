namespace Regard.App.ViewModels;

/// <summary>
/// Raised after an appointment, task, history entry or attachment was created, changed, completed or deleted,
/// so that every open view (calendar, tasks, contact tabs) can reload. Always raised on the UI thread.
/// </summary>
public static class ActivityChanges
{
    public static event Action? Changed;

    public static void Raise() => Changed?.Invoke();
}
