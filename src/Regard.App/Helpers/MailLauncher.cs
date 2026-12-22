namespace Regard.App.Helpers;

/// <summary>Opens a <c>mailto:</c> link with the program Windows has registered for it (needs WinUI/Windows types, so the tests use a fake instead).</summary>
public static class MailLauncher
{
    public static Task<bool> LaunchAsync(Uri uri) => Windows.System.Launcher.LaunchUriAsync(uri).AsTask();

    public static Task<MailResult> WriteAsync(string address) => MailActions.OpenAsync(address, LaunchAsync);
}
