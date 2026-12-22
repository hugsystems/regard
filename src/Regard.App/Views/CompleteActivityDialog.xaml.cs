using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Regard.App.ViewModels;

namespace Regard.App.Views;

/// <summary>Asks for the result text, then completes the activity (creates the history entries).</summary>
public sealed partial class CompleteActivityDialog : ContentDialog
{
    public ActivityCompleteViewModel ViewModel { get; }

    public CompleteActivityDialog(ActivityCompleteViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        Opened += (_, _) => ResultBox.Focus(FocusState.Programmatic);
    }

    private async void Complete_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            await ViewModel.CompleteAsync();
        }
        catch (Exception ex)
        {
            ErrorBar.Message = Regard.Core.UserMessages.Describe(ex);
            ErrorBar.IsOpen = true;
            args.Cancel = true;
        }
        finally { deferral.Complete(); }
    }
}
