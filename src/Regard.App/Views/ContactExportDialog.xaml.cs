using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Regard.App.Helpers;
using Regard.App.ViewModels;

namespace Regard.App.Views;

/// <summary>Column choice for the Excel export of the current contact list (K6).</summary>
public sealed partial class ContactExportDialog : ContentDialog
{
    public ObservableCollection<ExportColumnOption> Columns { get; }

    public ContactExportDialog(ObservableCollection<ExportColumnOption> columns, int rowCount, XamlRoot xamlRoot)
    {
        Columns = columns;
        XamlRoot = xamlRoot;
        InitializeComponent();
        Info.Text = L10n.Format("Export.Info", rowCount);
        UpdateButton();
    }

    private void Column_Changed(object sender, RoutedEventArgs e) => UpdateButton();

    private void UpdateButton()
    {
        var any = Columns.Any(c => c.IsSelected);
        IsPrimaryButtonEnabled = any;
        NoColumn.Visibility = Ui.Show(!any);
    }
}
