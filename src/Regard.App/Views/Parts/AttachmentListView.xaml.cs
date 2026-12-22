using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.Core.Services;

namespace Regard.App.Views.Parts;

/// <summary>Attachment list of the editor dialogs: add (picker), open, remove. Dropping files is handled by the dialog around it.</summary>
public sealed partial class AttachmentListView : UserControl
{
    private AttachmentListEditor? _editor;

    public AttachmentListView() => InitializeComponent();

    public AttachmentListEditor? Editor
    {
        get => _editor;
        set
        {
            if (_editor != null) _editor.Items.CollectionChanged -= Items_Changed;
            _editor = value;
            List.ItemsSource = value?.Items;
            if (value != null) value.Items.CollectionChanged += Items_Changed;
            UpdateHint();
        }
    }

    private void Items_Changed(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => UpdateHint();

    private void UpdateHint() => DropHint.Visibility = Ui.Show(_editor == null || _editor.Items.Count == 0);

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_editor == null) return;
        _editor.AddFiles(await FileActions.PickFilesAsync());
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not AttachmentChip chip) return;
        var path = chip.IsPending ? chip.SourcePath! : App.GetService<AttachmentService>().GetFullPath(chip.Existing!);
        if (!FileActions.Open(path, chip.Name))
            await ActivityDialogs.ShowMessageAsync(XamlRoot, L10n.Format("Attach.OpenFailed", chip.Name));
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is AttachmentChip chip) _editor?.Remove(chip);
    }
}
