using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Regard.App.Helpers;
using Regard.App.ViewModels;

namespace Regard.App.Views;

/// <summary>
/// Merge dialog: the contacts side by side, a radio button in the header picks the one to keep, a radio button per value picks what wins in each
/// field. Fields where all contacts agree (or only one has a value) are shown without a choice. The primary button merges.
/// The table is built once; a change of the kept contact only moves the check marks, so the keyboard focus stays where it is.
/// </summary>
public sealed partial class MergeDialog : ContentDialog
{
    private readonly Dictionary<long, RadioButton> _keepRadios = new();
    private readonly Dictionary<(string Field, long ContactId), RadioButton> _valueRadios = new();
    private bool _updating;   // check marks are being set from the view model: their events must not write back

    public MergeViewModel ViewModel { get; }

    public MergeDialog(MergeViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        TableScroll.MaxHeight = 460;
        Opened += (_, _) => FitToWindow();
        Build();
    }

    /// <summary>At the smallest window (650 px high) the table gets less room so that the buttons stay visible.</summary>
    private void FitToWindow()
    {
        if (XamlRoot is { } root) TableScroll.MaxHeight = Math.Clamp(root.Size.Height - 360, 140, 460);
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    private void Build()
    {
        Table.Children.Clear();
        Table.RowDefinitions.Clear();
        Table.ColumnDefinitions.Clear();
        _keepRadios.Clear();
        _valueRadios.Clear();
        Table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        foreach (var _ in ViewModel.Contacts) Table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 200 });

        // header: which contact stays
        Table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var corner = new TextBlock { Text = L10n.Get("Merge.KeepLabel"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        Table.Children.Add(corner);
        for (var i = 0; i < ViewModel.Contacts.Count; i++)
        {
            var contact = ViewModel.Contacts[i];
            var keep = new RadioButton
            {
                GroupName = "keep",
                Content = new TextBlock { Text = contact.Text, TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                IsChecked = contact.Id == ViewModel.KeepId,
                MinWidth = 0,
            };
            AutomationProperties.SetName(keep, L10n.Format("Merge.KeepName", contact.Text));
            ToolTipService.SetToolTip(keep, L10n.Format("Merge.ContactNumber", contact.Id));
            var id = contact.Id;
            keep.Checked += async (_, _) =>
            {
                if (_updating || id == ViewModel.KeepId) return;
                await ViewModel.SetKeepAsync(id);
                RefreshSelection();
            };
            Grid.SetColumn(keep, i + 1);
            Table.Children.Add(keep);
            _keepRadios[id] = keep;
        }

        var row = 1;
        foreach (var field in ViewModel.Fields)
        {
            Table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = field.Label, Foreground = Res("TextFillColorSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(label, row);
            Table.Children.Add(label);
            for (var i = 0; i < field.Cells.Count; i++)
            {
                var cell = field.Cells[i];
                var contact = ViewModel.Contacts[i];
                UIElement element;
                if (field.IsChoice)
                {
                    var radio = new RadioButton
                    {
                        GroupName = "field-" + field.Name,
                        Content = new TextBlock { Text = cell.Text, TextWrapping = TextWrapping.Wrap },
                        IsChecked = cell.IsSelected,
                        IsEnabled = !cell.IsEmpty,   // an empty value cannot win over a filled one
                        MinWidth = 0,
                    };
                    AutomationProperties.SetName(radio, L10n.Format("Merge.CellName", field.Label, contact.Text, cell.Text));
                    var fieldName = field.Name;
                    var contactId = cell.ContactId;
                    radio.Checked += (_, _) => { if (!_updating) ViewModel.Choose(fieldName, contactId); };
                    element = radio;
                    _valueRadios[(fieldName, contactId)] = radio;
                }
                else
                {
                    element = new TextBlock { Text = cell.Text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(28, 0, 0, 0) };
                }
                Grid.SetRow((FrameworkElement)element, row);
                Grid.SetColumn((FrameworkElement)element, i + 1);
                Table.Children.Add(element);
            }
            row++;
        }
    }

    /// <summary>After another contact was chosen to keep: sets the check marks to what the preview says. Nothing is rebuilt, the focus stays.</summary>
    private void RefreshSelection()
    {
        _updating = true;
        try
        {
            foreach (var (id, radio) in _keepRadios) radio.IsChecked = id == ViewModel.KeepId;
            foreach (var field in ViewModel.Fields.Where(f => f.IsChoice))
                foreach (var cell in field.Cells)
                    if (_valueRadios.TryGetValue((field.Name, cell.ContactId), out var radio) && radio.IsChecked != cell.IsSelected)
                        radio.IsChecked = cell.IsSelected;
        }
        finally { _updating = false; }
    }

    private async void Merge_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            if (!await ViewModel.MergeAsync())
            {
                ViewModel.Error = L10n.Format("Merge.Failed", ViewModel.Error);
                args.Cancel = true;
            }
        }
        finally { deferral.Complete(); }
    }
}
