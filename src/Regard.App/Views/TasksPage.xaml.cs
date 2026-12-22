using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Regard.App.ViewModels;

namespace Regard.App.Views;

public sealed partial class TasksPage : Page
{
    public TasksViewModel ViewModel { get; } = App.GetService<TasksViewModel>();

    public TasksPage() => InitializeComponent();

    // Reload on every visit: tasks were possibly completed elsewhere.
    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ActivityChanges.Changed += OnActivitiesChanged;
        await ViewModel.InitializeAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ActivityChanges.Changed -= OnActivitiesChanged;
        base.OnNavigatedFrom(e);
    }

    private void OnActivitiesChanged() => DispatcherQueue.TryEnqueue(async () => await ViewModel.InitializeAsync());

    /// <summary>"Neuer Eintrag" menu: Aufgabe, Termin or Anruf.</summary>
    private async void NewEntry_Click(object sender, RoutedEventArgs e)
    {
        var type = (sender as FrameworkElement)?.Tag as string ?? Regard.Core.ActivityTypes.Task;
        await ActivityDialogs.NewAsync(XamlRoot, DateTime.Today.AddHours(9), type: type);
    }

    private async void New_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await ActivityDialogs.NewAsync(XamlRoot, DateTime.Today.AddHours(9), type: Regard.Core.ActivityTypes.Task);
    }

    /// <summary>Right click menu per row (the template cannot bind the row object to a flyout directly).</summary>
    private void Row_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ActivityRow row } element) ActivityMenus.Attach(element, row);
    }

    private async void Row_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { } source && IsInsideCheckBox(source)) return;
        if (sender is FrameworkElement { DataContext: ActivityRow row })
            await ActivityDialogs.EditAsync(XamlRoot, row.Id);
    }

    private static bool IsInsideCheckBox(DependencyObject? element)
    {
        while (element != null)
        {
            if (element is CheckBox) return true;
            element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element);
        }
        return false;
    }

    /// <summary>The check box asks for the result text first; the list reloads afterwards either way (this also resets a cancelled check box).</summary>
    private async void Complete_Click(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        if (box.DataContext is not ActivityRow row) return;
        var done = await ActivityDialogs.CompleteAsync(XamlRoot, row);
        if (!done) box.IsChecked = false;
    }
}
