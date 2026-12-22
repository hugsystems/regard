using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Regard.App.ViewModels;

namespace Regard.App.Views;

/// <summary>"Anruf notieren": type Anruf and time now are preset, the cursor is in the result field, Enter saves.</summary>
public sealed partial class QuickCallDialog : ContentDialog
{
    public QuickCallViewModel ViewModel { get; }

    public QuickCallDialog(QuickCallViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Opened += (_, _) => ResultBox.Focus(FocusState.Programmatic);
    }

    private async void Save_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try { args.Cancel = !await ViewModel.SaveAsync(); }
        finally { deferral.Complete(); }
    }
}
