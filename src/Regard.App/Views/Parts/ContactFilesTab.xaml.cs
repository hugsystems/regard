using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Regard.App.Helpers;
using Regard.App.ViewModels;

namespace Regard.App.Views.Parts;

/// <summary>"Dateien" tab: all attachments of one contact (hosted by the contacts page; set <see cref="ContactId"/>). Dropped or picked files become a new history entry.</summary>
public sealed partial class ContactFilesTab : UserControl
{
    public static readonly DependencyProperty ContactIdProperty =
        DependencyProperty.Register(nameof(ContactId), typeof(long), typeof(ContactFilesTab), new PropertyMetadata(0L, OnContactIdChanged));

    public ContactFilesViewModel ViewModel { get; } = App.GetService<ContactFilesViewModel>();

    public ContactFilesTab() => InitializeComponent();

    public long ContactId
    {
        get => (long)GetValue(ContactIdProperty);
        set => SetValue(ContactIdProperty, value);
    }

    private static async void OnContactIdChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        await ((ContactFilesTab)d).ViewModel.LoadAsync((long)e.NewValue);

    private void Tab_Loaded(object sender, RoutedEventArgs e)
    {
        ActivityChanges.Changed += OnChanged;
        _ = ViewModel.LoadAsync(ContactId);
    }

    private void Tab_Unloaded(object sender, RoutedEventArgs e) => ActivityChanges.Changed -= OnChanged;

    private void OnChanged() => DispatcherQueue.TryEnqueue(async () => await ViewModel.ReloadAsync());

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (ContactId == 0) return;
        var files = await FileActions.PickFilesAsync();
        if (files.Count > 0) await ActivityDialogs.AddHistoryAsync(XamlRoot, ContactId, files);
    }

    private void Root_DragOver(object sender, DragEventArgs e) => FileActions.OnDragOver(e);

    private async void Root_Drop(object sender, DragEventArgs e)
    {
        var files = await FileActions.GetDroppedPathsAsync(e);
        if (ContactId != 0 && files.Count > 0) await ActivityDialogs.AddHistoryAsync(XamlRoot, ContactId, files);
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not FileRow row) return;
        if (!FileActions.Open(row.FullPath, row.Name))
            await ActivityDialogs.ShowMessageAsync(XamlRoot, L10n.Format("Attach.OpenFailed", row.Name));
    }

    private async void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not FileRow row) return;
        if (!FileActions.Reveal(row.FullPath))
            await ActivityDialogs.ShowMessageAsync(XamlRoot, L10n.Format("Attach.OpenFailed", row.Name));
    }
}
