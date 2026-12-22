using Microsoft.Win32;

namespace Regard.Updates;

/// <summary>
/// Where Velopack put the app. Velopack keeps one stable folder per install (<c>&lt;root&gt;\current</c>) and replaces it on every update,
/// so everything that must survive an update (PATH) points to a path that is the same for every version.
/// The install root is <c>%LOCALAPPDATA%\Regard.App</c>: the pack id is <see cref="PackId"/>, never "Regard", because
/// <c>%LOCALAPPDATA%\Regard</c> is the data folder and the uninstaller deletes the whole install folder.
/// </summary>
public sealed record InstallLayout(string RootDir, string CurrentDir, string AppExe, string CliExe)
{
    /// <summary>Velopack pack id = install folder name. Must differ from the data folder name <c>Regard</c> (a test checks it).</summary>
    public const string PackId = "Regard.App";
    /// <summary>The program for the window and the command line.</summary>
    public const string AppExeName = "Regard.exe";
    /// <summary>The console program next to it: what a terminal starts for "regard".</summary>
    public const string CliExeName = "Regard.com";

    /// <summary>Layout for the running app: <paramref name="baseDirectory"/> is the <c>current</c> folder.</summary>
    public static InstallLayout FromBaseDirectory(string baseDirectory)
    {
        var current = Path.GetFullPath(baseDirectory).TrimEnd('\\', '/');
        var root = Path.GetDirectoryName(current) ?? current;
        return new InstallLayout(root, current, Path.Combine(current, AppExeName), Path.Combine(current, CliExeName));
    }
}

/// <summary>Stops processes that run from a folder (before uninstall). A seam for tests.</summary>
public interface IProcessStopper
{
    /// <summary>Stops every Regard process whose exe is below <paramref name="folder"/> (not the current one); returns how many.</summary>
    int StopRegardUnder(string folder);
}

public sealed class SystemProcessStopper : IProcessStopper
{
    public int StopRegardUnder(string folder)
    {
        var stopped = 0;
        foreach (var p in OthersUnder(folder))
            using (p)
            {
                try { p.Kill(true); p.WaitForExit(5000); stopped++; }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { /* gone or not ours to stop */ }
            }
        return stopped;
    }

    /// <summary>How many other Regard processes (window or console) run from below <paramref name="folder"/>.</summary>
    public static int CountOthersUnder(string folder)
    {
        var processes = OthersUnder(folder).ToList();
        foreach (var p in processes) p.Dispose();
        return processes.Count;
    }

    private static IEnumerable<System.Diagnostics.Process> OthersUnder(string folder)
    {
        var prefix = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        // "Regard" is Regard.exe (the window); .NET strips only ".exe", so the console program is named "Regard.com".
        foreach (var name in new[] { "Regard", "Regard.com" })
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
            {
                var keep = false;
                try
                {
                    var path = p.MainModule?.FileName;
                    keep = p.Id != Environment.ProcessId && path is not null && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { /* gone or not ours */ }
                if (keep) yield return p; else p.Dispose();
            }
    }
}

/// <summary>
/// The Velopack install, update and uninstall hooks. Velopack itself creates and removes the Start-menu shortcut and the install folder;
/// the hooks add what Velopack does not know: the <c>current</c> folder on the user PATH (so "regard" works in any terminal).
/// The uninstall removes the PATH entry and the shortcut and the program files, and keeps the user data (%LOCALAPPDATA%\Regard: database,
/// attachments, settings, backups) because that folder is not the install folder.
/// All side effects go through injected parts: a registry root (the key that stands for HKCU, so tests use their own sub key) and a process stopper.
/// </summary>
public sealed class InstallHooks
{
    private readonly RegistryKey _userRoot;
    private readonly IProcessStopper _stopper;
    private readonly InstallLayout _layout;
    private readonly Action _environmentChanged;
    private readonly Action<string> _log;

    /// <param name="userRoot">HKCU, or a test key that stands for it (it gets the sub key Environment).</param>
    public InstallHooks(RegistryKey userRoot, IProcessStopper stopper, InstallLayout layout, Action environmentChanged, Action<string> log)
    {
        _userRoot = userRoot; _stopper = stopper; _layout = layout; _environmentChanged = environmentChanged; _log = log;
    }

    public const string TestRootEnvironmentVariable = "REGARD_TEST_REGISTRY_ROOT";
    public const string TestRootPrefix = @"Software\RegardTest_";
    public const string RealRootValue = "HKCU";
    /// <summary>The data folder variable of Core (<c>DataLocation.EnvVariable</c>); repeated here because this project does not reference Core.</summary>
    public const string DataDirEnvironmentVariable = "REGARD_DATA_DIR";

    /// <summary>
    /// Builds the hooks for this process. A run with its own data folder (<c>REGARD_DATA_DIR</c>) never touches the user's real registry:
    /// it writes to the test key named in <c>REGARD_TEST_REGISTRY_ROOT</c>, or does nothing (returns null).
    /// </summary>
    public static InstallHooks? CreateForCurrentProcess(Action<string> log)
    {
        var isolated = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DataDirEnvironmentVariable));
        var layout = InstallLayout.FromBaseDirectory(AppContext.BaseDirectory);
        if (!isolated) return new InstallHooks(Registry.CurrentUser, new SystemProcessStopper(), layout, UserEnvironment.Broadcast, log);

        var test = Environment.GetEnvironmentVariable(TestRootEnvironmentVariable);
        // "HKCU": tools\local-release-test.ps1 -RealPath checks the real user PATH on purpose (the script restores it and compares it with a snapshot).
        if (string.Equals(test, RealRootValue, StringComparison.OrdinalIgnoreCase))
            return new InstallHooks(Registry.CurrentUser, new SystemProcessStopper(), layout, UserEnvironment.Broadcast, log);
        if (string.IsNullOrWhiteSpace(test) || !test.StartsWith(TestRootPrefix, StringComparison.OrdinalIgnoreCase)) return null;
        return new InstallHooks(Registry.CurrentUser.CreateSubKey(test)!, new SystemProcessStopper(), layout, () => { }, log);
    }

    /// <summary>After install and after every update (runs in the new version).</summary>
    public Task AfterInstallOrUpdateAsync(string version, CancellationToken ct = default)
    {
        UserEnvironment.AddToPath(_userRoot, _layout.CurrentDir);
        _environmentChanged();
        _log($"Installed {version}; PATH contains {_layout.CurrentDir}");
        return Task.CompletedTask;
    }

    /// <summary>Before the uninstall: stop running Regard processes and remove the PATH entry. The data folder is never touched.</summary>
    public Task BeforeUninstallAsync(CancellationToken ct = default)
    {
        var stopped = _stopper.StopRegardUnder(_layout.RootDir);
        _log($"Regard processes stopped: {stopped}");
        UserEnvironment.RemoveFromPath(_userRoot, _layout.CurrentDir);
        _environmentChanged();
        _log("PATH entry removed. User data and backups are kept.");
        return Task.CompletedTask;
    }
}
