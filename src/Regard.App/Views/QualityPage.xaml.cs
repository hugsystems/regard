using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using Regard.App.Helpers;
using Regard.App.ViewModels;

namespace Regard.App.Views;

/// <summary>
/// "Datenpflege": quality score with its explanation, data quality issues (ignore / show ignored / undo, open the contact), care hints
/// (listed apart, not in the score) and duplicate groups (merge dialog). Reads, ignores and merges only through Core services.
/// </summary>
public sealed partial class QualityPage : Page
{
    private bool _initialized;

    public QualityViewModel ViewModel { get; } = App.GetService<QualityViewModel>();

    public QualityPage()
    {
        InitializeComponent();
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(QualityViewModel.IssuesTabText) or nameof(QualityViewModel.DuplicatesTabText) or nameof(QualityViewModel.CareTabText)) UpdateTabTexts();
        };
        UpdateTabTexts();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.LoadAsync();   // data may have changed since the page was last shown
        if (!_initialized)
        {
            _initialized = true;
            // --tab care|duplicates (screenshots): show this tab first.
            var first = App.StartArgs.Tab switch { "care" => TabCare, "duplicates" => TabDuplicates, _ => TabIssues };
            first.IsSelected = true;
            Tabs_SelectionChanged(Tabs, null!);
        }
    }

    private void UpdateTabTexts()
    {
        if (!ViewModel.Loaded) return;
        TabIssues.Text = ViewModel.IssuesTabText;
        TabCare.Text = ViewModel.CareTabText;
        TabDuplicates.Text = ViewModel.DuplicatesTabText;
    }

    private void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var selected = sender.SelectedItem ?? TabIssues;
        IssuesPanel.Visibility = Ui.Show(ReferenceEquals(selected, TabIssues));
        CarePanel.Visibility = Ui.Show(ReferenceEquals(selected, TabCare));
        DuplicatesPanel.Visibility = Ui.Show(ReferenceEquals(selected, TabDuplicates));
    }

    private async void Recheck_Click(object sender, RoutedEventArgs e) => await ViewModel.LoadAsync();

    // A ToggleButton flips itself on click; the view model decides what is selected, so the button is set back to that.
    private void Kind_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not (FrameworkElement { Tag: IssueKindRow row } and ToggleButton button)) return;
        ViewModel.ToggleKind(row);
        button.IsChecked = row.IsSelected;
        AllChip.IsChecked = ViewModel.AllSelected;
    }

    private void CareKind_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not (FrameworkElement { Tag: IssueKindRow row } and ToggleButton button)) return;
        ViewModel.ToggleCareKind(row);
        button.IsChecked = row.IsSelected;
        CareAllChip.IsChecked = ViewModel.CareAllSelected;
    }

    private void AllKinds_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SelectAll();
        AllChip.IsChecked = true;
    }

    private void AllCareKinds_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SelectAllCare();
        CareAllChip.IsChecked = true;
    }

    private void IssueList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue && args.Item is IssueRow row) AutomationProperties.SetName(args.ItemContainer, row.RowName);
    }

    /// <summary>"Ignorieren" / "Wieder anzeigen": persisted per contact and kind; ignoring offers "Rückgängig".</summary>
    private async void Ignore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: IssueRow row }) return;
        if (row.Ignored) await ViewModel.UnignoreAsync(row);
        else await ViewModel.IgnoreAsync(row);
    }

    /// <summary>"Gruppe ignorieren" / "Wieder anzeigen" at a group of possible duplicates.</summary>
    private async void IgnoreGroup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DuplicateRow group }) return;
        if (group.Ignored) await ViewModel.UnignoreGroupAsync(group);
        else await ViewModel.IgnoreGroupAsync(group);
    }

    private async void Undo_Click(object sender, RoutedEventArgs e) => await ViewModel.UndoIgnoreAsync();

    private void UndoBar_Closed(InfoBar sender, object args) => ViewModel.DismissUndo();

    /// <summary>"Öffnen": switches to the contacts page with this contact selected.</summary>
    private void OpenContact_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: long id }) App.MainWindow?.NavigateToContact(id);
    }

    private async void Merge_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DuplicateRow group }) return;
        var vm = App.GetService<MergeViewModel>();
        await vm.InitializeAsync(group.Contacts);
        var dialog = new MergeDialog(vm) { XamlRoot = XamlRoot };
        if (!await ActivityDialogs.ShowDialogAsync(dialog)) return;
        MergedBar.Message = L10n.Get("Quality.Merged");
        MergedBar.IsOpen = true;
        await ViewModel.LoadAsync();
    }
}
