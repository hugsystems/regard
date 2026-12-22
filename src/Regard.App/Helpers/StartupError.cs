using System.Runtime.InteropServices;

namespace Regard.App.Helpers;

/// <summary>Dialogs for problems that stop the start before any window exists (the demo guard refusing a folder, a data folder without Regard data).</summary>
public static class StartupError
{
    private const uint MB_OK = 0x0, MB_YESNO = 0x4, MB_ICONERROR = 0x10, MB_ICONWARNING = 0x30;
    private const int IDYES = 6;
    private const int ButtonCreate = 101, ButtonQuit = 102;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
    private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);

    public static void Show(string message) =>
        MessageBox(IntPtr.Zero, message, L10n.Get("Safety.StartupTitle"), MB_OK | MB_ICONERROR);

    /// <summary>
    /// "In the folder … there is no Regard data": the user decides between "Neu anlegen" (a new, empty data folder there) and "Beenden".
    /// Returns true for "Neu anlegen". With a task dialog (own button names); a plain Yes/No message box if that is not available.
    /// </summary>
    public static bool AskCreateDataFolder(string problem)
    {
        var title = L10n.Get("Safety.StartupTitle");
        var question = L10n.Get("Startup.CreateQuestion");
        try { return TaskDialogChoice(title, problem, question, L10n.Get("Startup.Create"), L10n.Get("Startup.Quit")); }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or InvalidOperationException)
        {
            return MessageBox(IntPtr.Zero, problem + "\n\n" + question + "\n\n" + L10n.Get("Startup.YesNoHint"), title, MB_YESNO | MB_ICONWARNING) == IDYES;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct TaskDialogButton
    {
        public int Id;
        public IntPtr Text;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct TaskDialogConfig
    {
        public uint Size;
        public IntPtr Parent, Instance;
        public uint Flags, CommonButtons;
        public IntPtr WindowTitle, MainIcon, MainInstruction, Content;
        public uint ButtonCount;
        public IntPtr Buttons;
        public int DefaultButton;
        public uint RadioButtonCount;
        public IntPtr RadioButtons;
        public int DefaultRadioButton;
        public IntPtr VerificationText, ExpandedInformation, ExpandedControlText, CollapsedControlText, FooterIcon, Footer, Callback, CallbackData;
        public uint Width;
    }

    [DllImport("comctl32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int TaskDialogIndirect(ref TaskDialogConfig config, out int button, out int radio, out bool verification);

    private static bool TaskDialogChoice(string title, string instruction, string content, string create, string quit)
    {
        const uint TDF_ALLOW_DIALOG_CANCELLATION = 0x0008;
        const int TD_WARNING_ICON = 0xFFFF;
        var strings = new List<IntPtr>();
        IntPtr Str(string text) { var p = Marshal.StringToHGlobalUni(text); strings.Add(p); return p; }
        var buttonSize = Marshal.SizeOf<TaskDialogButton>();
        var buttons = Marshal.AllocHGlobal(buttonSize * 2);
        try
        {
            Marshal.StructureToPtr(new TaskDialogButton { Id = ButtonCreate, Text = Str(create) }, buttons, false);
            Marshal.StructureToPtr(new TaskDialogButton { Id = ButtonQuit, Text = Str(quit) }, buttons + buttonSize, false);
            var config = new TaskDialogConfig
            {
                Flags = TDF_ALLOW_DIALOG_CANCELLATION,
                WindowTitle = Str(title),
                MainIcon = new IntPtr(TD_WARNING_ICON),
                MainInstruction = Str(instruction),
                Content = Str(content),
                ButtonCount = 2,
                Buttons = buttons,
                DefaultButton = ButtonQuit,   // Enter ends the program: nothing is created by accident
            };
            config.Size = (uint)Marshal.SizeOf<TaskDialogConfig>();
            var hr = TaskDialogIndirect(ref config, out var pressed, out _, out _);
            if (hr != 0) throw new InvalidOperationException("TaskDialogIndirect: 0x" + hr.ToString("X"));
            return pressed == ButtonCreate;
        }
        finally
        {
            foreach (var p in strings) Marshal.FreeHGlobal(p);
            Marshal.FreeHGlobal(buttons);
        }
    }
}
