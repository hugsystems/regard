using System.Diagnostics;
using Microsoft.UI.Xaml;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Regard.App.Helpers;

namespace Regard.App.Views.Parts;

/// <summary>Opening, revealing, picking and dropping files (shell and WinRT calls, so not part of the tested view models).</summary>
public static class FileActions
{
    /// <summary>
    /// Opens the file with the program registered for its type. Programs, scripts and shortcuts
    /// (<see cref="Regard.Core.Services.AttachmentService.IsPotentiallyUnsafe"/>) are not started directly: a warning dialog comes first
    /// ("Im Ordner anzeigen" is the default button, "Trotzdem öffnen" the explicit choice). For those files the result is true when the
    /// dialog was shown; the file is opened or revealed after the answer.
    /// </summary>
    public static bool Open(string path, string? displayName = null)
    {
        if (!File.Exists(path)) return false;
        if (Regard.Core.Services.AttachmentService.IsPotentiallyUnsafe(displayName ?? path))
        {
            _ = ConfirmUnsafeAsync(path, displayName ?? Path.GetFileName(path));
            return true;
        }
        return Launch(path);
    }

    private static bool Launch(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    private static async Task ConfirmUnsafeAsync(string path, string name)
    {
        try
        {
            var root = App.MainWindow?.Content?.XamlRoot;
            if (root is null) { Reveal(path); return; } // no window to ask in: show, never run
            var dialog = new Microsoft.UI.Xaml.Controls.ContentDialog
            {
                XamlRoot = root,
                Title = L10n.Get("Safety.UnsafeTitle"),
                Content = new Microsoft.UI.Xaml.Controls.TextBlock
                {
                    Text = L10n.Format("Safety.UnsafeText", name, Path.GetExtension(name).ToLowerInvariant()),
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 440,
                },
                PrimaryButtonText = L10n.Get("Safety.Reveal"),
                SecondaryButtonText = L10n.Get("Safety.OpenAnyway"),
                CloseButtonText = L10n.Get("Safety.Cancel"),
                DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Primary,
            };
            var answer = await dialog.ShowAsync();
            if (answer == Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary) Reveal(path);
            else if (answer == Microsoft.UI.Xaml.Controls.ContentDialogResult.Secondary) Launch(path);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // another dialog is open: do nothing rather than run a program unasked
        }
    }

    /// <summary>Shows the file selected in Explorer.</summary>
    public static bool Reveal(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>File picker (several files) for the main window.</summary>
    public static async Task<List<string>> PickFilesAsync()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add("*");
        if (App.MainWindow is { } window)
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
        var files = await picker.PickMultipleFilesAsync();
        return files?.Select(f => f.Path).ToList() ?? new List<string>();
    }

    /// <summary>DragOver handler: accept files from Explorer as a copy.</summary>
    public static void OnDragOver(DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = L10n.Get("Attach.DropCaption");
            e.DragUIOverride.IsGlyphVisible = true;
        }
    }

    /// <summary>Paths of the dropped files (folders are skipped).</summary>
    public static async Task<List<string>> GetDroppedPathsAsync(DragEventArgs e)
    {
        var paths = new List<string>();
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return paths;
        var deferral = e.GetDeferral();
        try
        {
            foreach (var item in await e.DataView.GetStorageItemsAsync())
                if (item is IStorageFile file) paths.Add(file.Path);
        }
        finally { deferral.Complete(); }
        return paths;
    }
}
