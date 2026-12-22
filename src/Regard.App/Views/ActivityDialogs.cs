using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.App.Views.Parts;
using Regard.Core.Services;

namespace Regard.App.Views;

/// <summary>Opens the dialogs of appointments, tasks and history entries. Every method returns true when something was saved or deleted.</summary>
public static class ActivityDialogs
{
    private static T Get<T>() where T : notnull => App.Services.GetRequiredService<T>();

    /// <summary>New appointment or task; <paramref name="contactId"/> links a contact from the start.</summary>
    public static async Task<bool> NewAsync(XamlRoot root, DateTime start, bool allDay = false, long? contactId = null, string? type = null)
    {
        var vm = Get<ActivityEditorViewModel>();
        var contacts = new List<ContactLabel>();
        if (contactId is { } id && (await Get<ContactFileService>().GetLabelsAsync(new[] { id })).TryGetValue(id, out var label))
            contacts.Add(label);
        vm.InitializeNew(start, allDay, contacts, type ?? Regard.Core.ActivityTypes.Meeting);
        return await ShowAsync(new ActivityEditorDialog(vm) { XamlRoot = root });
    }

    public static async Task<bool> EditAsync(XamlRoot root, long activityId)
    {
        var vm = Get<ActivityEditorViewModel>();
        if (!await vm.InitializeEditAsync(activityId))
        {
            await ShowMessageAsync(root, L10n.Get("Activity.Gone"));
            ActivityChanges.Raise();
            return false;
        }
        return await ShowAsync(new ActivityEditorDialog(vm) { XamlRoot = root });
    }

    public static Task<bool> CompleteAsync(XamlRoot root, ActivityRow row)
    {
        var vm = Get<ActivityCompleteViewModel>();
        vm.Initialize(row);
        return ShowAsync(new CompleteActivityDialog(vm) { XamlRoot = root });
    }

    public static async Task<bool> DeleteAsync(XamlRoot root, ActivityRow row)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = L10n.Get("Activity.Delete.Title"),
            Content = new TextBlock { Text = L10n.Format("Activity.Delete.Text", row.Subject), TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = L10n.Get("Activity.Delete.Confirm"),
            CloseButtonText = L10n.Get("Activity.Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
        await Get<ActivityService>().DeleteAsync(row.Id);
        ActivityChanges.Raise();
        return true;
    }

    public static Task<bool> AddHistoryAsync(XamlRoot root, long contactId, IEnumerable<string>? files = null)
    {
        var vm = Get<HistoryEntryEditorViewModel>();
        vm.InitializeNew(contactId, files);
        return ShowAsync(new HistoryEntryDialog(vm) { XamlRoot = root });
    }

    public static async Task<bool> EditHistoryAsync(XamlRoot root, long historyId)
    {
        var vm = Get<HistoryEntryEditorViewModel>();
        if (!await vm.InitializeEditAsync(historyId))
        {
            ActivityChanges.Raise();
            return false;
        }
        return await ShowAsync(new HistoryEntryDialog(vm) { XamlRoot = root });
    }

    public static async Task<bool> DeleteHistoryAsync(XamlRoot root, HistoryRow row)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = L10n.Get("History.Delete.Title"),
            Content = new TextBlock { Text = L10n.Format("History.Delete.Text", row.Subject), TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = L10n.Get("Activity.Delete.Confirm"),
            CloseButtonText = L10n.Get("Activity.Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
        await Get<HistoryService>().DeleteAsync(row.Id);
        ActivityChanges.Raise();
        return true;
    }

    public static async Task ShowMessageAsync(XamlRoot root, string text, string? title = null)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 },
            CloseButtonText = L10n.Get("Activity.Close"),
        };
        await ShowAsync(dialog);
    }

    /// <summary>Shows any dialog of the app (one at a time); true when its primary button was used.</summary>
    public static Task<bool> ShowDialogAsync(ContentDialog dialog) => ShowAsync(dialog);

    /// <summary>Shows any dialog of the app (one at a time) and returns which button closed it; null when another dialog is open (nothing is shown then).</summary>
    public static async Task<ContentDialogResult?> ShowDialogResultAsync(ContentDialog dialog)
    {
        if (_open) return null;
        _open = true;
        try { return await dialog.ShowAsync(); }
        finally { _open = false; }
    }

    /// <summary>Shows the dialog (primary button = saved). Only one ContentDialog can be open at a time; a second call is ignored.</summary>
    private static async Task<bool> ShowAsync(ContentDialog dialog)
    {
        if (_open) return false;
        _open = true;
        try { return await dialog.ShowAsync() == ContentDialogResult.Primary; }
        finally { _open = false; }
    }

    private static bool _open;
}
