using Regard.Localization;

namespace Regard.Cli;

/// <summary>Help text (current language) built from the registered commands.</summary>
public static class CliHelp
{
    private static string GlobalText => Loc.Get("Cli.GlobalText");

    public static int Overview(TextWriter w, bool json)
    {
        if (json)
        {
            w.WriteLine(CliOutput.ToJson(CliRegistry.All.Select(c => new { command = c.Name, summary = c.Summary, usage = c.Usage })));
            return 0;
        }
        w.WriteLine(Loc.Get("Cli.CliHelp.RegardContactManagementUsageRegard"));
        w.WriteLine();
        w.WriteLine(Loc.Get("Cli.CliHelp.CommandsDetailsRegardHelpCommand"));
        var width = CliRegistry.All.Max(c => c.Name.Length);
        foreach (var c in CliRegistry.All)
            w.WriteLine($"  {c.Name.PadRight(width)}  {c.Summary}");
        w.WriteLine(Loc.Format("Cli.CliHelp.ShowHelp", "help [command]".PadRight(width)));
        w.WriteLine(Loc.Format("Cli.CliHelp.ShowTheVersion", "--version".PadRight(width)));
        w.WriteLine();
        w.WriteLine(GlobalText);
        return 0;
    }

    public static int Show(TextWriter w, IReadOnlyList<string> words, bool json)
    {
        if (words.Count == 0) return Overview(w, json);

        var matches = CliRegistry.All
            .Where(c => c.Words.Length >= words.Count && words.Select((x, i) => string.Equals(x, c.Words[i], StringComparison.OrdinalIgnoreCase)).All(b => b))
            .ToList();
        if (matches.Count == 0)
            throw new UsageException(Loc.Format("Cli.CliHelp.UnknownCommandOverviewRegardHelp", string.Join(' ', words)));

        if (json)
        {
            w.WriteLine(CliOutput.ToJson(matches.Select(c => new
            {
                command = c.Name, summary = c.Summary, usage = c.Usage, options = c.OptionNames, flags = c.FlagNames, examples = c.Examples ?? [],
            })));
            return 0;
        }

        foreach (var c in matches)
        {
            w.WriteLine($"regard {c.Usage}");
            w.WriteLine($"  {c.Summary}");
            if (matches.Count == 1 || words.Count >= c.Words.Length)
            {
                if (c.OptionNames.Length > 0) w.WriteLine(Loc.Get("Cli.CliHelp.Options") + string.Join(" ", c.OptionNames.Select(o => "--" + o)));
                if (c.FlagNames.Length > 0) w.WriteLine(Loc.Get("Cli.CliHelp.Flags") + string.Join(" ", c.FlagNames.Select(o => "--" + o)));
                foreach (var e in c.Examples ?? []) w.WriteLine(Loc.Get("Cli.CliHelp.Example") + e);
            }
            if (matches.Count > 1) w.WriteLine();
        }
        if (matches.Count == 1) { w.WriteLine(); w.WriteLine(GlobalText); }
        return 0;
    }
}
