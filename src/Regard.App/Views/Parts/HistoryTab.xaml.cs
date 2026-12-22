using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Regard.App.Helpers;
using Regard.App.ViewModels;

namespace Regard.App.Views.Parts;

/// <summary>"Verlauf" tab: history of one contact, newest first, with type filter (hosted by the contacts page; set <see cref="ContactId"/>).</summary>
public sealed partial class HistoryTab : UserControl
{
    public static readonly DependencyProperty ContactIdProperty =
        DependencyProperty.Register(nameof(ContactId), typeof(long), typeof(HistoryTab), new PropertyMetadata(0L, OnContactIdChanged));

    public HistoryTabViewModel ViewModel { get; } = App.GetService<HistoryTabViewModel>();

    public HistoryTab() => InitializeComponent();

    /// <summary>
    /// Timeline icon per history type (Segoe Fluent Icons). Brief (document, E8A5) and Sonstiges (info circle, E946) differ clearly;
    /// the other types keep the glyphs of <see cref="ActivityText.HistoryGlyph"/>.
    /// </summary>
    public static string IconFor(string type) => type switch
    {
        Regard.Core.HistoryTypes.Letter => "",
        Regard.Core.HistoryTypes.Other => "",
        _ => ActivityText.HistoryGlyph(type),
    };

    public long ContactId
    {
        get => (long)GetValue(ContactIdProperty);
        set => SetValue(ContactIdProperty, value);
    }

    private static async void OnContactIdChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        await ((HistoryTab)d).ViewModel.LoadAsync((long)e.NewValue);

    private void Tab_Loaded(object sender, RoutedEventArgs e)
    {
        ActivityChanges.Changed += OnChanged;
        _ = ViewModel.LoadAsync(ContactId);   // data may have changed while the tab was not loaded
    }

    private void Tab_Unloaded(object sender, RoutedEventArgs e) => ActivityChanges.Changed -= OnChanged;

    private void OnChanged() => DispatcherQueue.TryEnqueue(async () => await ViewModel.ReloadAsync());

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (ContactId != 0) await ActivityDialogs.AddHistoryAsync(XamlRoot, ContactId);
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        var button = (FrameworkElement)sender;
        if (button.DataContext is not HistoryRow row) return;
        var menu = new MenuFlyout();
        var edit = new MenuFlyoutItem { Text = L10n.Get("Activity.Menu.Edit"), Icon = new FontIcon { Glyph = ActivityText.EditGlyph } };
        edit.Click += async (_, _) => await ActivityDialogs.EditHistoryAsync(XamlRoot, row.Id);
        var delete = new MenuFlyoutItem { Text = L10n.Get("Activity.Menu.Delete"), Icon = new FontIcon { Glyph = ActivityText.DeleteGlyph } };
        delete.Click += async (_, _) => await ActivityDialogs.DeleteHistoryAsync(XamlRoot, row);
        menu.Items.Add(edit);
        menu.Items.Add(delete);
        menu.ShowAt(button);
    }

    private async void Attachment_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not AttachmentChip { Existing: { } file } chip) return;
        if (!FileActions.Open(ViewModel.FullPath(file), chip.Name))
            await ActivityDialogs.ShowMessageAsync(XamlRoot, L10n.Format("Attach.OpenFailed", chip.Name));
    }
}
