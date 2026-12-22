using System.Diagnostics;
using Windows.Storage.Pickers;

namespace Regard.App.Helpers;

/// <summary>File pickers for the unpackaged app (they need the window handle) and small shell helpers.</summary>
public static class Pickers
{
    private static nint WindowHandle => WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);

    /// <summary>"Save as" picker. Returns the chosen path or null when cancelled.</summary>
    public static async Task<string?> SaveAsync(string suggestedName, string typeLabel, string extension)
    {
        var picker = new FileSavePicker { SuggestedFileName = suggestedName };
        picker.FileTypeChoices.Add(typeLabel, new List<string> { extension });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHandle);
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }

    /// <summary>
    /// "Open" picker for one file type. Returns the chosen path or null when cancelled. With <paramref name="startFolder"/> the dialog opens in that
    /// folder (the backup folder for "Sicherung wiederherstellen…"); a folder that is not there is ignored.
    /// </summary>
    public static async Task<string?> OpenAsync(string extension, string? startFolder = null)
    {
        if (startFolder is not null && Directory.Exists(startFolder))
        {
            // The Windows App SDK picker takes a real folder path as start (the classic one only a few well-known locations).
            var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(App.MainWindow!.AppWindow.Id) { SuggestedFolder = startFolder };
            picker.FileTypeFilter.Add(extension);
            var result = await picker.PickSingleFileAsync();
            return result?.Path;
        }
        var classic = new FileOpenPicker();
        classic.FileTypeFilter.Add(extension);
        WinRT.Interop.InitializeWithWindow.Initialize(classic, WindowHandle);
        var file = await classic.PickSingleFileAsync();
        return file?.Path;
    }

    /// <summary>"Choose folder" picker. Returns the chosen folder or null when cancelled.</summary>
    public static async Task<string?> FolderAsync()
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHandle);
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    /// <summary>Opens a file or folder with its default application.</summary>
    public static void Open(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
}

/// <summary>Restarts the app after a restore: the data on disk changed under the running instance.</summary>
public static class AppRestart
{
    /// <summary>
    /// Starts this program again with the same start arguments plus <c>--wait-for-pid</c> (the new instance waits until this process has ended,
    /// so the single-instance key is free; see <see cref="RestartArguments.WaitForProcess"/>) and ends this one. No helper shell involved.
    /// </summary>
    public static void RestartAndExit()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        foreach (var arg in RestartArguments.ForRestart(Environment.GetCommandLineArgs().Skip(1), Environment.ProcessId)) start.ArgumentList.Add(arg);
        Process.Start(start);
        Microsoft.UI.Xaml.Application.Current.Exit();
    }
}
