using Regard.Localization;
namespace Regard.Cli;

/// <summary>Arguments of one command after the command words and the global options were removed.</summary>
public sealed class ParsedArgs
{
    public List<string> Positionals { get; } = new();
    public Dictionary<string, List<string>> Options { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Flags { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Own small parser: <c>--option value</c>, <c>--option=value</c>, <c>--flag</c>; options may repeat.</summary>
public static class CliParser
{
    /// <summary>Removes <c>--demo --json --yes --data-dir X --lang X --help</c> wherever they stand.</summary>
    public static GlobalOptions ExtractGlobals(IReadOnlyList<string> args, out List<string> rest)
    {
        bool demo = false, json = false, yes = false, help = false, create = false;
        string? dataDir = null, lang = null;
        rest = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            switch (a.ToLowerInvariant())
            {
                case "--demo": demo = true; continue;
                case "--json": json = true; continue;
                case "--yes": case "-y": yes = true; continue;
                case "--create": create = true; continue;
                case "--help": case "-h": case "-?": case "/?": help = true; continue;
                case "--lang":
                    if (i + 1 >= args.Count) throw new UsageException(Loc.Get("Cli.Parser.LangNeedsValue"));
                    lang = args[++i];
                    continue;
                case "--data-dir":
                    if (i + 1 >= args.Count) throw new UsageException(Loc.Get("Cli.CliParser.DataDirNeedsAFolder"));
                    dataDir = args[++i];
                    continue;
            }
            if (a.StartsWith("--lang=", StringComparison.OrdinalIgnoreCase)) { lang = a["--lang=".Length..]; continue; }
            if (a.StartsWith("--data-dir=", StringComparison.OrdinalIgnoreCase)) { dataDir = a["--data-dir=".Length..]; continue; }
            rest.Add(a);
        }
        return new GlobalOptions(demo, json, yes, dataDir, help, create, lang);
    }

    /// <summary>Finds the command with the longest matching word list at the start of <paramref name="rest"/>; null if none.</summary>
    public static CliCommand? FindCommand(IReadOnlyList<string> rest, out int wordCount)
    {
        CliCommand? best = null;
        wordCount = 0;
        foreach (var c in CliRegistry.All)
        {
            if (c.Words.Length > rest.Count || c.Words.Length <= wordCount) continue;
            var ok = true;
            for (var i = 0; i < c.Words.Length && ok; i++)
                ok = string.Equals(c.Words[i], rest[i], StringComparison.OrdinalIgnoreCase);
            if (ok) { best = c; wordCount = c.Words.Length; }
        }
        return best;
    }

    public static ParsedArgs ParseArguments(CliCommand command, IReadOnlyList<string> tokens)
    {
        var p = new ParsedArgs();
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (!t.StartsWith('-') || t.Length < 2 || !t.StartsWith("--"))
            {
                if (t.StartsWith('-') && t.Length > 1 && !long.TryParse(t, out _))
                    throw new UsageException(Loc.Format("Cli.CliParser.UnknownOptionHelpRegardHelp", t, command.Name));
                p.Positionals.Add(t);
                continue;
            }

            var body = t[2..];
            string? inline = null;
            var eq = body.IndexOf('=');
            if (eq >= 0) { inline = body[(eq + 1)..]; body = body[..eq]; }

            if (command.FlagNames.Contains(body, StringComparer.OrdinalIgnoreCase))
            {
                if (inline == null || !inline.Equals("false", StringComparison.OrdinalIgnoreCase)) p.Flags.Add(body);
            }
            else if (command.OptionNames.Contains(body, StringComparer.OrdinalIgnoreCase))
            {
                string value;
                if (inline != null) value = inline;
                else if (i + 1 < tokens.Count) value = tokens[++i];
                else throw new UsageException(Loc.Format("Cli.CliParser.NeedsAValue", body));
                if (!p.Options.TryGetValue(body, out var list)) p.Options[body] = list = new List<string>();
                list.Add(value);
            }
            else
                throw new UsageException(Loc.Format("Cli.CliParser.UnknownOptionForHelpRegard", body, command.Name, command.Name));
        }
        return p;
    }

    /// <summary>Splits a command line like a shell does (double quotes group words); used by the parity test.</summary>
    public static List<string> Split(string line)
    {
        var result = new List<string>();
        var cur = new System.Text.StringBuilder();
        var inQuote = false;
        var has = false;
        foreach (var ch in line)
        {
            if (ch == '"') { inQuote = !inQuote; has = true; }
            else if (char.IsWhiteSpace(ch) && !inQuote)
            {
                if (has) { result.Add(cur.ToString()); cur.Clear(); has = false; }
            }
            else { cur.Append(ch); has = true; }
        }
        if (has) result.Add(cur.ToString());
        return result;
    }
}
