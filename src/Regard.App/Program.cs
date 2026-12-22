using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Regard.App.Helpers;

namespace Regard.App;

/// <summary>
/// Own entry point (DISABLE_XAML_GENERATED_MAIN): one instance per key. A second start hands over to the running instance (which comes
/// to the front) and ends at once. The demo mode has its own key, so a demo start never lands in a real instance.
/// </summary>
public static class Program
{
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);

    [STAThread]
    private static int Main(string[] args)
    {
        // Velopack install/update/uninstall hooks (W7-C): when the installer calls us with a hook argument this runs the hook and ends the process.
        // The Run() call has to be written here: vpk pack looks for it in the IL of this method.
        Regard.Updates.UpdateBootstrap.Configure(Velopack.VelopackApp.Build()).Run();

        // CLI hook. Must stay the first real statement: a command line run ends here, before anything of WinUI (and the single instance) starts.
        if (Regard.Cli.CliEntry.IsCliInvocation(args)) return Regard.Cli.CliEntry.Run(args);

        // After a restore the old instance restarts us (--wait-for-pid): wait until it is gone so that the single-instance key is free.
        if (RestartArguments.WaitProcessId(args) is { } oldInstance) RestartArguments.WaitForProcess(oldInstance);

        WinRT.ComWrappersSupport.InitializeComWrappers();

        var startArgs = StartArguments.Parse(Environment.GetCommandLineArgs().Skip(1));
        // A screenshot run (--capture) is its own instance (key with the process id): it never hands over to a running window and never gets one redirected into it.
        var key = startArgs.Capture != null ? $"regard-capture-{Environment.ProcessId}" : InstanceKey.For(startArgs.Demo);
        var instance = AppInstance.FindOrRegisterForKey(key);
        if (!instance.IsCurrent)
        {
            RedirectToRunningInstance(instance);
            return 0;
        }

        // An update that was downloaded in the background installs now and starts again (W7-C). Not for screenshot runs and runs with a data folder of their own (tests).
        if (startArgs.Capture == null && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Regard.Core.DataLocation.EnvVariable))
            && Regard.Updates.UpdateCoordinator.TryApplyPendingAtStart(new Regard.Updates.VelopackUpdateClient())) return 0;

        instance.Activated += (_, _) => App.OnRedirectedActivation();
        Application.Start(_ =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
        return 0;
    }

    private static void RedirectToRunningInstance(AppInstance running)
    {
        try
        {
            AllowSetForegroundWindow((int)running.ProcessId);
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            // RedirectActivationToAsync must not run on this STA thread (it waits for a message loop that does not exist here).
            Task.Run(async () => await running.RedirectActivationToAsync(activation)).Wait(TimeSpan.FromSeconds(20));
        }
        catch (Exception ex)
        {
            App.LogCrash("Redirect failed: " + ex);
        }
    }
}
