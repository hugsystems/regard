using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.App.Views.Parts;
using Regard.Core.Services;

namespace Regard.App.Views;

/// <summary>New or edit dialog of an appointment or task.</summary>
public sealed partial class ActivityEditorDialog : ContentDialog
{
    public ActivityEditorViewModel ViewModel { get; }

    public ActivityEditorDialog(ActivityEditorViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Files.Editor = viewModel.Attachments;
        // Date and time pickers show the formats of the chosen language.
        StartDatePicker.DateFormat = EndDatePicker.DateFormat = L10n.PickerDateFormat;
        StartTimePicker.ClockIdentifier = EndTimePicker.ClockIdentifier = L10n.PickerClock;
        SyncPickers();
        ViewModel.PropertyChanged += (_, _) => SyncPickers();
        Opened += (_, _) => SubjectBox.Focus(FocusState.Programmatic);
    }

    /// <summary>The view model is the source of truth; pickers follow it (the end moves with the start).</summary>
    private void SyncPickers()
    {
        var start = new DateTimeOffset(ViewModel.StartDate.Date);
        var end = new DateTimeOffset(ViewModel.EndDate.Date);
        if (StartDatePicker.Date != start) StartDatePicker.Date = start;
        if (EndDatePicker.Date != end) EndDatePicker.Date = end;
        if (StartTimePicker.Time != ViewModel.StartTime) StartTimePicker.Time = ViewModel.StartTime;
        if (EndTimePicker.Time != ViewModel.EndTime) EndTimePicker.Time = ViewModel.EndTime;
    }

    private void StartDate_Changed(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (args.NewDate is { } d) ViewModel.StartDate = d.DateTime.Date;
    }

    private void EndDate_Changed(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (args.NewDate is { } d) ViewModel.EndDate = d.DateTime.Date;
    }

    private void StartTime_Changed(object sender, TimePickerValueChangedEventArgs args) => ViewModel.StartTime = args.NewTime;
    private void EndTime_Changed(object sender, TimePickerValueChangedEventArgs args) => ViewModel.EndTime = args.NewTime;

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

    private async void ContactBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        var text = sender.Text;
        var found = await ViewModel.SuggestContactsAsync(text);
        if (sender.Text == text) sender.ItemsSource = found;   // ignore an answer to outdated input
    }

    private void ContactBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is ContactLabel c)
        {
            ViewModel.AddContact(c);
            sender.Text = "";
        }
    }

    private async void ContactBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is ContactLabel c) ViewModel.AddContact(c);
        else if ((await ViewModel.SuggestContactsAsync(args.QueryText, 1)).FirstOrDefault() is { } first) ViewModel.AddContact(first);
        sender.Text = "";
        sender.ItemsSource = null;
    }

    private void RemoveContact_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ContactLabel c) ViewModel.RemoveContact(c);
    }

    private void Root_DragOver(object sender, DragEventArgs e) => FileActions.OnDragOver(e);

    private async void Root_Drop(object sender, DragEventArgs e) =>
        ViewModel.Attachments.AddFiles(await FileActions.GetDroppedPathsAsync(e));
}
