using System.Diagnostics;

namespace Regard.App.Helpers;

/// <summary>UI-free part of the restart after a restore (tested without WinUI).</summary>
public static class RestartArguments
{
    /// <summary>The restarted instance waits for this process (id follows) to end before it takes the single-instance key.</summary>
    public const string WaitOption = "--wait-for-pid";

    /// <summary>How long the new instance waits for the old one (the old one may still make its last backup).</summary>
    public static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(30);

    /// <summary>Arguments to start again with: the start page and mode stay, one-off options (reset, screenshot, wait) are dropped.</summary>
    public static IEnumerable<string> CarryOver(IEnumerable<string> args)
    {
        var list = args.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var a = list[i];
            if (a.Equals("--demo-reset", StringComparison.OrdinalIgnoreCase)) { yield return "--demo"; continue; }
            if (a.Equals("--capture", StringComparison.OrdinalIgnoreCase) || a.Equals("--capture-delay", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--select", StringComparison.OrdinalIgnoreCase) || a.Equals("--tab", StringComparison.OrdinalIgnoreCase)
                || a.Equals(WaitOption, StringComparison.OrdinalIgnoreCase)) { i++; continue; }
            yield return a;
        }
    }

    /// <summary>The arguments of the new process: <see cref="CarryOver"/> plus the wait for <paramref name="processId"/>.</summary>
    public static IReadOnlyList<string> ForRestart(IEnumerable<string> args, int processId) =>
        CarryOver(args).Append(WaitOption).Append(processId.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();

    /// <summary>The process id after <see cref="WaitOption"/>; null when the option is not there or not a number.</summary>
    public static int? WaitProcessId(IEnumerable<string> args)
    {
        var list = args.ToList();
        var i = list.FindIndex(a => a.Equals(WaitOption, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < list.Count && int.TryParse(list[i + 1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    /// <summary>Waits (at most <see cref="WaitLimit"/>) until the process with this id has ended; returns at once when it is not running.</summary>
    public static void WaitForProcess(int processId, TimeSpan? limit = null)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            process.WaitForExit(limit ?? WaitLimit);
        }
        catch (ArgumentException) { /* not running (any more): nothing to wait for */ }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
