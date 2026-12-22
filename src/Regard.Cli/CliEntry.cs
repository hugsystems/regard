using System.Globalization;
using System.Reflection;
using System.Text;
using Regard.Core;
using Regard.Localization;

namespace Regard.Cli;

/// <summary>
/// Entry of the command line. <c>Regard.exe</c> calls <see cref="IsCliInvocation"/> first thing in Main and, when true,
/// <see cref="Run(string[])"/> instead of starting WinUI. <c>Regard.com</c> (console companion) calls <see cref="RunConsole"/>.
/// Exit codes: 0 ok, 1 error, 2 usage, 3 confirmation required (a destructive command without <c>--yes</c>; nothing was changed),
/// 4 needs attention (<c>backup auto status</c>: the last automatic backup failed or is too old).
/// </summary>
public static class CliEntry
{
    public const int Ok = 0, Failed = 1, Usage = 2, ConfirmationRequired = 3, NeedsAttention = 4;

    private static readonly string[] HelpWords = ["help", "version", "--help", "-h", "-?", "/?", "--version"];

    /// <summary>True when the first word (after global options such as --demo) is a command; false means: start the window.</summary>
    public static bool IsCliInvocation(IReadOnlyList<string> args)
    {
        if (args.Count == 0) return false;
        GlobalOptions g;
        List<string> rest;
        try { g = CliParser.ExtractGlobals(args, out rest); }
        catch (UsageException) { return false; }
        if (rest.Count == 0) return g.Help;
        return HelpWords.Contains(rest[0], StringComparer.OrdinalIgnoreCase)
            || CliRegistry.All.Any(c => string.Equals(c.Words[0], rest[0], StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Window program: attaches to the console of the parent, runs the command, never prompts.</summary>
    public static int Run(string[] args)
    {
        ParentConsole.Attach();
        try
        {
            using var output = Utf8(Console.OpenStandardOutput());
            using var error = Utf8(Console.OpenStandardError());
            return Run(args, output, error, new CliEnvironment());
        }
        finally { ParentConsole.Detach(); }
    }

    /// <summary>Console program (<c>Regard.com</c>): asks before destructive commands when stdin is a terminal.</summary>
    public static int RunConsole(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        using var output = Utf8(Console.OpenStandardOutput());
        using var error = Utf8(Console.OpenStandardError());
        var env = new CliEnvironment { PromptInput = Console.IsInputRedirected ? null : Console.In };
        return Run(args, output, error, env);
    }

    /// <summary>In-process run with given writers (tests, hosts).</summary>
    public static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter error, CliEnvironment? env = null) =>
        RunAsync(args, output, error, env ?? new CliEnvironment()).GetAwaiter().GetResult();

    /// <summary>
    /// Checks a command line without running it: command words and option names must exist. Returns null when it is valid,
    /// otherwise the reason. Used by the parity test.
    /// </summary>
    public static string? Validate(IReadOnlyList<string> args)
    {
        try
        {
            var g = CliParser.ExtractGlobals(args, out var rest);
            if (rest.Count > 0 && HelpWords.Contains(rest[0], StringComparer.OrdinalIgnoreCase)) return null;
            if (rest.Count == 0) return g.Help ? null : "no command";
            var cmd = CliParser.FindCommand(rest, out var n) ?? throw new UsageException(Loc.Format("Cli.CliEntry.UnknownCommand", string.Join(' ', rest.Take(2))));
            CliParser.ParseArguments(cmd, rest.Skip(n).ToList());
            return null;
        }
        catch (UsageException ex) { return ex.Message; }
    }

    private static StreamWriter Utf8(Stream s) => new(s, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };

    internal static async Task<int> RunAsync(IReadOnlyList<string> args, TextWriter output, TextWriter error, CliEnvironment env)
    {
        var json = args.Contains("--json", StringComparer.OrdinalIgnoreCase);
        CliServices? services = null;
        try
        {
            var g = CliParser.ExtractGlobals(args, out var rest);
            json = g.Json;
            using var language = ApplyLanguage(g, env);

            if (rest.Count == 0)
            {
                CliHelp.Overview(output, g.Json);
                return g.Help ? Ok : Usage;
            }
            var first = rest[0].ToLowerInvariant();
            if (first is "--version" or "version") return PrintVersion(output, g.Json);
            if (first == "help") return CliHelp.Show(output, rest.Skip(1).ToList(), g.Json);

            var cmd = CliParser.FindCommand(rest, out var wordCount);
            if (cmd == null)
            {
                var group = CliRegistry.All.Where(c => string.Equals(c.Words[0], rest[0], StringComparison.OrdinalIgnoreCase)).ToList();
                if (group.Count == 0) throw new UsageException(Loc.Format("Cli.CliEntry.UnknownCommandHelpRegardHelp", rest[0]));
                if (g.Help) return CliHelp.Show(output, [rest[0]], g.Json);
                throw new UsageException(Loc.Format("Cli.CliEntry.SubcommandMissingOrUnknownHelp", rest[0], string.Join(", ", group.Select(c => c.Words[^1])), rest[0]));
            }
            if (g.Help) return CliHelp.Show(output, cmd.Words.ToList(), g.Json);

            var parsed = CliParser.ParseArguments(cmd, rest.Skip(wordCount).ToList());
            if (cmd.NeedsDatabase)
            {
                var location = RequireUsableDataFolder(g, env);
                services = await CliServices.OpenAsync(location, env.Time);
            }
            var ctx = new CliContext(cmd, parsed, g, output, error, env, services);
            return await cmd.Run(ctx);
        }
        catch (ConfirmationRequiredException ex) { return Fail(ex.Message, ConfirmationRequired, json, output, error); }
        catch (UsageException ex) { return Fail(ex.Message, Usage, json, output, error); }
        catch (CliFailure ex) { return Fail(ex.Message, Failed, json, output, error); }
        // Core rejected the input (the rules live there, the CLI only shows the message): a malformed value is a usage error (2),
        // a reference to something that does not exist (a linked contact) is a failure (1).
        catch (RegardValidationException ex) { return Fail(ex.Message, ex.NotFound ? Failed : Usage, json, output, error); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var text = Environment.GetEnvironmentVariable("REGARD_CLI_DEBUG") == "1" ? ex.ToString() : UserMessages.Describe(ex);
            return Fail(text, Failed, json, output, error);
        }
        finally { services?.Dispose(); }
    }

    /// <summary>
    /// Chooses the language of this run (<c>--lang</c>, then REGARD_LANG, then the setting in settings.json, then Windows, then English) and
    /// applies it to the texts and to the number formats until the result is disposed.
    /// </summary>
    private static IDisposable ApplyLanguage(GlobalOptions g, CliEnvironment env)
    {
        if (g.Lang != null && !LanguageSettings.IsValid(g.Lang)) throw new UsageException(Loc.Format("Cli.Error.Language", g.Lang));
        string chosen;
        try { chosen = LanguageSettings.Choose(g.Lang, env.GetEnv(LanguageSettings.EnvVariable), DataLocation.Resolve(g.Demo, env.GetEnv, null, g.DataDir).DataDir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { chosen = UiLanguage.Choose(g.Lang, env.GetEnv(LanguageSettings.EnvVariable)); }
        var culture = UiLanguage.Resolve(chosen);
        var scope = Loc.Scope(chosen);
        var (before, beforeUi) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        return new Restore(() =>
        {
            scope.Dispose();
            CultureInfo.CurrentCulture = before;
            CultureInfo.CurrentUICulture = beforeUi;
        });
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    /// <summary>
    /// A typo in <c>--data-dir</c> or in the environment variable <c>REGARD_DATA_DIR</c> must not silently create an empty database
    /// (a scheduled backup would then "succeed" on nothing): such a folder has to hold Regard data unless <c>--create</c> (or <c>--demo</c>,
    /// which generates its data) is given. The default folder is created on the first start.
    /// </summary>
    private static DataLocation RequireUsableDataFolder(GlobalOptions g, CliEnvironment env)
    {
        var check = DataFolderGuard.Check(g.Demo, g.DataDir, g.Create, env.GetEnv);
        if (check.Problem != null)
        {
            if (!check.CanCreate) throw new CliFailure(check.Problem);
            throw new CliFailure(check.Problem + Loc.Get("Cli.CliEntry.CheckThePathOrCreate"));
        }
        return check.Location;
    }

    private static int Fail(string message, int code, bool json, TextWriter output, TextWriter error)
    {
        if (json)
            output.WriteLine(code == ConfirmationRequired
                ? CliOutput.ToJson(new { confirmationRequired = true, message, error = message, exitCode = code })
                : CliOutput.ToJson(new { error = message, exitCode = code }));
        else error.WriteLine(Loc.Get("Cli.CliEntry.Error") + message);
        return code;
    }

    internal static string Version =>
        typeof(CliEntry).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.1.0";

    private static int PrintVersion(TextWriter output, bool json)
    {
        if (json) output.WriteLine(CliOutput.ToJson(new { name = "Regard", version = Version }));
        else output.WriteLine("Regard " + Version);
        return Ok;
    }
}
