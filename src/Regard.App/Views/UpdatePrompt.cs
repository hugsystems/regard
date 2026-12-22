using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Regard.App.Helpers;
using Regard.Updates;

namespace Regard.App.Views;

/// <summary>
/// The dialog an automatic check opens when it finds an update the user should decide about (see <see cref="UpdateCoordinator.PromptRequested"/>):
/// release notes of every version in between, "Install" (downloads with progress, then "Install and restart"), "Remind me later" (24 hours) and
/// "Skip this version" (missing for a critical release). The choices are stored by the coordinator; this class only shows them.
/// </summary>
public static class UpdatePrompt
{
    public static async Task ShowOfferAsync(MainWindow window, UpdateCoordinator coordinator, UpdateOffer offer)
    {
        if (window.Content?.XamlRoot is not { } root) return;
        var downloaded = false;
        var progress = new ProgressBar { Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = L10n.Get("Update.Heading"),
            PrimaryButtonText = L10n.Get("Update.Install"),
            SecondaryButtonText = L10n.Get("Update.Later"),
            CloseButtonText = offer.Critical ? "" : L10n.Get("Update.Skip"),   // a critical release cannot be skipped
            DefaultButton = ContentDialogButton.Primary,
            Content = BuildContent(offer, progress, status),
        };
        if (offer.Critical) { status.Text = L10n.Get("Update.Critical"); status.Visibility = Visibility.Visible; }

        void OnChanged() => dialog.DispatcherQueue.TryEnqueue(() => progress.Value = coordinator.Progress);
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            if (downloaded) return;                          // second click: close the dialog, the code below installs
            var deferral = args.GetDeferral();
            try
            {
                args.Cancel = true;                          // stay open: download first, then offer "Install and restart"
                dialog.IsPrimaryButtonEnabled = false;
                progress.Visibility = Visibility.Visible;
                status.Visibility = Visibility.Visible;
                status.Text = L10n.Get("Update.DownloadingShort");
                coordinator.Changed += OnChanged;
                try
                {
                    await coordinator.DownloadAsync();
                    if (coordinator.State == UpdateState.Ready)
                    {
                        downloaded = true;
                        progress.Value = 100;
                        status.Text = L10n.Get("Update.Downloaded");
                        dialog.PrimaryButtonText = L10n.Get("Update.InstallRestart");
                    }
                    else
                    {
                        status.Text = L10n.Format("Update.DownloadFailed", coordinator.Error ?? "");
                        progress.Visibility = Visibility.Collapsed;
                    }
                }
                finally { coordinator.Changed -= OnChanged; }
                dialog.IsPrimaryButtonEnabled = true;
            }
            finally { deferral.Complete(); }
        };

        var result = await ActivityDialogs.ShowDialogResultAsync(dialog);
        switch (result)
        {
            case ContentDialogResult.Primary when downloaded:
                if (coordinator.InstallAfterExit(restart: true)) window.Close();   // Velopack installs when this process has ended
                break;
            case ContentDialogResult.Secondary:
                coordinator.RemindLater();
                break;
            case ContentDialogResult.None:
                coordinator.SkipVersion();                                          // "Skip this version" (a critical release: nothing)
                break;
        }
    }

    /// <summary>"Regard was updated to version X", shown once after an update (with a link to the release notes).</summary>
    public static async Task ShowUpdatedAsync(MainWindow window, string version)
    {
        if (window.Content?.XamlRoot is not { } root) return;
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = L10n.Format("Update.InstalledTitle", version),
            Content = new TextBlock { Text = L10n.Get("Update.InstalledText"), TextWrapping = TextWrapping.Wrap, MaxWidth = 440 },
            PrimaryButtonText = L10n.Get("Update.ReleaseNotes"),
            CloseButtonText = L10n.Get("Activity.Close"),
        };
        if (await ActivityDialogs.ShowDialogResultAsync(dialog) == ContentDialogResult.Primary)
        {
            try { Pickers.Open($"{VelopackUpdateClient.RepositoryUrl}/releases/tag/v{version}"); }
            catch (Exception ex) { App.LogCrash("Could not open the release notes: " + ex.Message); }
        }
    }

    private static UIElement BuildContent(UpdateOffer offer, ProgressBar progress, TextBlock status)
    {
        var root = new StackPanel { MinWidth = 440, MaxWidth = 560 };
        root.Children.Add(new TextBlock
        {
            Text = L10n.Format("Update.Versions", offer.Version, offer.CurrentVersion),
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            TextWrapping = TextWrapping.Wrap,
        });
        root.Children.Add(new TextBlock { Text = L10n.Get("Update.NotesTitle"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 0) });
        root.Children.Add(new ScrollViewer { MaxHeight = 280, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(0, 0, 12, 0), Content = BuildNotes(offer.Notes) });
        root.Children.Add(progress);
        root.Children.Add(status);
        return root;
    }

    /// <summary>The notes of every version in between as formatted text: headings, bullets, bold, italic, code and links.</summary>
    private static RichTextBlock BuildNotes(IReadOnlyList<ReleaseNote> notes)
    {
        var rich = new RichTextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        foreach (var note in notes)
        {
            var title = new Paragraph { FontWeight = FontWeights.SemiBold, FontSize = 16, Margin = new Thickness(0, 8, 0, 4) };
            title.Inlines.Add(new Run { Text = L10n.Format("Update.NotesVersion", note.Version) });
            rich.Blocks.Add(title);
            var blocks = ReleaseNotes.Parse(note.Markdown);
            if (blocks.Count == 0)
            {
                var none = new Paragraph();
                none.Inlines.Add(new Run { Text = L10n.Get("Update.NoNotes") });
                rich.Blocks.Add(none);
            }
            foreach (var block in blocks)
            {
                var p = new Paragraph { Margin = new Thickness(block.Kind == NoteBlockKind.Bullet ? 12 : 0, 2, 0, 2) };
                if (block.Kind == NoteBlockKind.Heading) { p.FontWeight = FontWeights.SemiBold; p.Margin = new Thickness(0, 8, 0, 2); }
                if (block.Kind == NoteBlockKind.Bullet) p.Inlines.Add(new Run { Text = "•  " });
                foreach (var span in block.Spans) p.Inlines.Add(ToInline(span));
                rich.Blocks.Add(p);
            }
        }
        return rich;
    }

    private static Inline ToInline(NoteSpan span)
    {
        if (span.Url is not null)
        {
            var link = new Hyperlink { NavigateUri = new Uri(span.Url) };
            link.Inlines.Add(new Run { Text = span.Text });
            return link;
        }
        var run = new Run { Text = span.Text };
        if (span.Bold) run.FontWeight = FontWeights.SemiBold;
        if (span.Italic) run.FontStyle = Windows.UI.Text.FontStyle.Italic;
        if (span.Code) run.FontFamily = new FontFamily("Consolas");
        return run;
    }
}
