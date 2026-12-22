using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Regard.App.Helpers;
using Regard.App.ViewModels;

namespace Regard.App.Views.Parts;

/// <summary>Add or edit one history entry (type, date, subject, details, attachments).</summary>
public sealed partial class HistoryEntryDialog : ContentDialog
{
    public HistoryEntryEditorViewModel ViewModel { get; }

    public HistoryEntryDialog(HistoryEntryEditorViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Files.Editor = viewModel.Attachments;
        DatePicker.DateFormat = L10n.PickerDateFormat;
        TimePick.ClockIdentifier = L10n.PickerClock;
        SyncPickers();
        Opened += (_, _) => SubjectBox.Focus(FocusState.Programmatic);
    }

    private void SyncPickers()
    {
        DatePicker.Date = new DateTimeOffset(ViewModel.Date.Date);
        TimePick.Time = ViewModel.EntryTime;
    }

    private void Date_Changed(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (args.NewDate is { } d) ViewModel.Date = d.DateTime.Date;
    }

    private void Time_Changed(object sender, TimePickerValueChangedEventArgs args) => ViewModel.EntryTime = args.NewTime;

    private async void Save_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            args.Cancel = !await ViewModel.SaveAsync();
        }
        catch (Exception ex)
        {
            ViewModel.Error = Regard.Core.UserMessages.Describe(ex);
            args.Cancel = true;
        }
        finally { deferral.Complete(); }
    }

    private void Root_DragOver(object sender, DragEventArgs e) => FileActions.OnDragOver(e);

    private async void Root_Drop(object sender, DragEventArgs e) =>
        ViewModel.Attachments.AddFiles(await FileActions.GetDroppedPathsAsync(e));
}
