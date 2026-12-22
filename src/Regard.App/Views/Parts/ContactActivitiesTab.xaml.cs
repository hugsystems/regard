using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Regard.App.ViewModels;

namespace Regard.App.Views.Parts;

/// <summary>"Termine" tab: open and completed appointments of one contact (hosted by the contacts page; set <see cref="ContactId"/>).</summary>
public sealed partial class ContactActivitiesTab : UserControl
{
    public static readonly DependencyProperty ContactIdProperty =
        DependencyProperty.Register(nameof(ContactId), typeof(long), typeof(ContactActivitiesTab), new PropertyMetadata(0L, OnContactIdChanged));

    public ActivityTabViewModel ViewModel { get; } = App.GetService<ActivityTabViewModel>();

    public ContactActivitiesTab() => InitializeComponent();

    public long ContactId
    {
        get => (long)GetValue(ContactIdProperty);
        set => SetValue(ContactIdProperty, value);
    }

    private static async void OnContactIdChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        await ((ContactActivitiesTab)d).ViewModel.LoadAsync((long)e.NewValue);

    private void Tab_Loaded(object sender, RoutedEventArgs e)
    {
        ActivityChanges.Changed += OnChanged;
        _ = ViewModel.LoadAsync(ContactId);
    }

    private void Tab_Unloaded(object sender, RoutedEventArgs e) => ActivityChanges.Changed -= OnChanged;

    private void OnChanged() => DispatcherQueue.TryEnqueue(async () => await ViewModel.ReloadAsync());

    /// <summary>New appointment with this contact already linked.</summary>
    private async void New_Click(object sender, RoutedEventArgs e)
    {
        if (ContactId != 0) await ActivityDialogs.NewAsync(XamlRoot, DateTime.Today.AddHours(9), contactId: ContactId);
    }

    private void Item_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ActivityRow row } element) ActivityMenus.Attach(element, row);
    }

    private async void Item_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { } src && src is Button or FontIcon) return;
        if (sender is FrameworkElement { DataContext: ActivityRow row }) await ActivityDialogs.EditAsync(XamlRoot, row.Id);
    }

    private async void Complete_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ActivityRow row) await ActivityDialogs.CompleteAsync(XamlRoot, row);
    }
}
