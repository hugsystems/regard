using System.Diagnostics;
using Regard.Localization;

namespace Regard.Cli;

/// <summary>Wrong or missing arguments (exit code 2).</summary>
public sealed class UsageException(string message) : Exception(message);

/// <summary>The command understood its arguments but could not do the job (exit code 1).</summary>
public sealed class CliFailure(string message) : Exception(message);

/// <summary>A destructive command was called without <c>--yes</c> in a non-interactive run (exit code 3: nothing was changed, repeat with --yes).</summary>
public sealed class ConfirmationRequiredException(string message) : Exception(message);

/// <summary>One command: words (<c>contact add</c>), the options it accepts and its handler.</summary>
public sealed record CliCommand(
    string[] Words,
    string SummaryText,
    string Usage,
    Func<CliContext, Task<int>> Run,
    string[]? Options = null,
    string[]? Flags = null,
    bool NeedsDatabase = true,
    string[]? Examples = null)
{
    public string Name => string.Join(' ', Words);

    /// <summary>One line for the help, in the current language (<c>Cli.Summary.&lt;words&gt;</c>); the text given at registration is the fallback.</summary>
    public string Summary
    {
        get
        {
            var key = "Cli.Summary." + string.Join('.', Words);
            return Loc.Has(key) ? Loc.Get(key) : SummaryText;
        }
    }
    public string[] OptionNames => Options ?? [];
    public string[] FlagNames => Flags ?? [];
}

/// <summary>Everything a command touches outside the data folder; a seam so tests never start programs.</summary>
public sealed class CliEnvironment
{
    public Func<string, string?> GetEnv { get; init; } = Environment.GetEnvironmentVariable;
    public TimeProvider Time { get; init; } = TimeProvider.System;
    /// <summary>Opens a stored attachment with the shell (default: the program registered for the file type).</summary>
    public Action<string> OpenFile { get; init; } = path =>
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    /// <summary>Shows a stored attachment selected in Explorer (<c>explorer.exe /select,"path"</c>).</summary>
    public Action<string> RevealFile { get; init; } = path =>
        Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
    /// <summary>Opens a URI (<c>mailto:</c>) with the program Windows has registered for it (default: <c>ShellExecute</c>).</summary>
    public Action<string> OpenUri { get; init; } = uri =>
        Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
    /// <summary>Answers for confirmation prompts; null = never prompt (a missing <c>--yes</c> is refused with exit code 2).</summary>
    public TextReader? PromptInput { get; init; }
}

/// <summary>The options that every command understands.</summary>
/// <param name="Lang"><c>--lang en|de</c>: the language of the output for this run (otherwise REGARD_LANG, the setting, the Windows language).</param>
/// <param name="Create">With <c>--data-dir</c>: the folder may be new (a database is created); otherwise it must already hold regard.db.</param>
public sealed record GlobalOptions(bool Demo, bool Json, bool Yes, string? DataDir, bool Help, bool Create = false, string? Lang = null);
