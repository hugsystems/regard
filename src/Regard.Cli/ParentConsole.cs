using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Regard.Cli;

/// <summary>
/// Gives the window program (no console) the console of its parent for the time of one command, like Mailgrove.
/// Redirected handles (<c>&gt; file</c>, pipes) are kept. Without a parent console (Explorer, Task Scheduler) nothing is attached.
/// </summary>
internal static class ParentConsole
{
    private const int AttachParentProcess = -1;
    private const int StdOutput = -11, StdError = -12;
    private static bool _attached;

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AttachConsole(int processId);
    [DllImport("kernel32.dll")] private static extern bool FreeConsole();
    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetStdHandle(int which, IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    public static void Attach()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            _attached = AttachConsole(AttachParentProcess);
            if (!_attached) return;
            // Never stdin: cmd does not wait for a window program, so both would read the same console input.
            Rebind(StdOutput, "CONOUT$");
            Rebind(StdError, "CONOUT$");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
    }

    public static void Detach()
    {
        if (!_attached) return;
        try { Console.Out.Flush(); Console.Error.Flush(); } catch (IOException) { }
        FreeConsole();
        _attached = false;
    }

    private static void Rebind(int which, string device)
    {
        var current = GetStdHandle(which);
        if (current != IntPtr.Zero && current != new IntPtr(-1)) return; // redirected: keep it
        const uint genericReadWrite = 0xC0000000, shareReadWrite = 3, openExisting = 3;
        var handle = CreateFile(device, genericReadWrite, shareReadWrite, IntPtr.Zero, openExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid) return;
        SetStdHandle(which, handle.DangerousGetHandle());
        handle.SetHandleAsInvalid(); // stays open until the process ends
    }
}
