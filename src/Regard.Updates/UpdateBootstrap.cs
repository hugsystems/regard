using Velopack;

namespace Regard.Updates;

/// <summary>The first thing <c>Regard.exe</c> does: let Velopack run its install, update and uninstall hooks.</summary>
public static class UpdateBootstrap
{
    /// <summary>
    /// When the installer calls the app with a hook argument (after install, after update, before uninstall), this runs the hook and ends the
    /// process here; a normal start continues. A downloaded update is not applied by Velopack at start (that would also happen for a command-line
    /// call of Regard.exe): the window start applies it, see <see cref="UpdateCoordinator.TryApplyPendingAtStart"/>.
    /// A hook that fails is logged and never fails the install or the update (the hooks have only a few seconds).
    /// </summary>
    /// <remarks>
    /// The caller must write <c>Configure(VelopackApp.Build()).Run()</c> itself in <c>Main</c>: <c>vpk pack</c> checks the IL of the entry assembly
    /// for a direct call of <c>VelopackApp.Run</c> and refuses the package otherwise ("Unable to verify VelopackApp is called").
    /// </remarks>
    public static VelopackApp Configure(VelopackApp app) => app
        .SetAutoApplyOnStartup(false)
        .OnAfterInstallFastCallback(v => Hook(h => h.AfterInstallOrUpdateAsync(v.ToString())))
        .OnAfterUpdateFastCallback(v => Hook(h => h.AfterInstallOrUpdateAsync(v.ToString())))
        .OnBeforeUninstallFastCallback(_ => Hook(h => h.BeforeUninstallAsync()));

    private static void Hook(Func<InstallHooks, Task> run)
    {
        var layout = InstallLayout.FromBaseDirectory(AppContext.BaseDirectory);
        var logFile = Path.Combine(layout.RootDir, "install-hooks.log");   // inside the install folder: it goes away with the uninstall
        void Log(string text)
        {
            try { File.AppendAllText(logFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* logging must never fail the hook */ }
        }
        try
        {
            var hooks = InstallHooks.CreateForCurrentProcess(Log);
            if (hooks is null) { Log("Isolated run (own data folder): the registry is left alone."); return; }
            Task.Run(() => run(hooks)).GetAwaiter().GetResult();
        }
        catch (Exception ex) { Log("Hook failed: " + ex); }
    }
}
