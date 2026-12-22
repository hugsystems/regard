using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Regard.Cli;

namespace Regard.Cli.Tests;

/// <summary>
/// docs/parity.md lists every GUI action with its CLI command (P-A, P-B, P-C sections).
/// Every command written there must be accepted by the CLI parser (words and option names), and every CLI command must be used by some row.
/// </summary>
public class ParityTests
{
    private static string ParityFile([CallerFilePath] string here = "")
    {
        var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "docs", "parity.md"));
        Assert.True(File.Exists(path), "docs/parity.md not found at " + path);
        return path;
    }

    private static List<(string Section, string Gui, string Cli)> Rows()
    {
        var rows = new List<(string, string, string)>();
        var section = "";
        foreach (var line in File.ReadAllLines(ParityFile()))
        {
            if (line.StartsWith("## ")) { section = line[3..].Trim(); continue; }
            if (!line.StartsWith('|')) continue;
            var cells = line.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (cells.Length < 2 || cells[0].StartsWith("GUI action") || cells[0].StartsWith("---")) continue;
            foreach (Match m in Regex.Matches(cells[1], "`([^`]+)`"))
                rows.Add((section, cells[0], m.Groups[1].Value));
        }
        return rows;
    }

    [Fact]
    public void Parity_file_has_the_three_sections_with_rows()
    {
        var rows = Rows();
        foreach (var section in new[] { "Contacts (P-A)", "Appointments, history, attachments (P-B)", "Miscellaneous (P-C)" })
            Assert.Contains(rows, r => r.Section == section);
    }

    [Fact]
    public void Every_command_in_parity_md_is_recognized_by_the_parser()
    {
        var problems = new List<string>();
        foreach (var (section, gui, cli) in Rows())
        {
            var error = CliEntry.Validate(CliParser.Split(cli));
            if (error != null) problems.Add($"[{section}] {gui}: `{cli}` -> {error}");
        }
        Assert.True(problems.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Every_cli_command_appears_in_parity_md()
    {
        var used = new HashSet<string>();
        foreach (var (_, _, cli) in Rows())
        {
            var tokens = CliParser.Split(cli);
            CliParser.ExtractGlobals(tokens, out var rest);
            if (CliParser.FindCommand(rest, out _) is { } c) used.Add(c.Name);
        }
        var missing = CliRegistry.All.Select(c => c.Name).Where(n => !used.Contains(n)).ToList();
        Assert.True(missing.Count == 0, "No parity row for: " + string.Join(", ", missing));
    }

    [Fact]
    public void Validate_rejects_unknown_words_and_options()
    {
        Assert.Null(CliEntry.Validate(["contact", "list", "--where", "plz^=777"]));
        Assert.NotNull(CliEntry.Validate(["contact", "liste"]));
        Assert.NotNull(CliEntry.Validate(["contact", "list", "--farbe", "rot"]));
        Assert.NotNull(CliEntry.Validate(["nonsense"]));
    }

    [Fact]
    public void Command_names_are_unique_and_documented()
    {
        var names = CliRegistry.All.Select(c => c.Name).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var c in CliRegistry.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Summary), c.Name);
            Assert.False(string.IsNullOrWhiteSpace(c.Usage), c.Name);
        }
    }
}
