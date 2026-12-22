using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Regard.App.Helpers;

namespace Regard.App.Tests;

/// <summary>
/// docs/parity.md rows may start with a GUI action identifier in backticks (`contacts.new` Neuer Kontakt).
/// Both directions: every identifier of <see cref="GuiActions.All"/> has a row, every identifier in the table exists.
/// </summary>
public class GuiParityTests
{
    private static string ParityFile([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "docs", "parity.md"));

    private static List<(string Id, string Cli)> Rows()
    {
        var rows = new List<(string, string)>();
        foreach (var line in File.ReadAllLines(ParityFile()))
        {
            if (!line.StartsWith('|')) continue;
            var cells = line.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (cells.Length < 2) continue;
            var m = Regex.Match(cells[0], @"^`([a-z0-9]+(?:[.\-][a-z0-9]+)*)`");
            if (!m.Success) continue;
            rows.Add((m.Groups[1].Value, cells[1]));
        }
        return rows;
    }

    [Fact]
    public void Every_gui_action_has_a_row_with_a_cli_command()
    {
        var rows = Rows();
        var problems = new List<string>();
        foreach (var id in GuiActions.All)
        {
            var row = rows.FirstOrDefault(r => r.Id == id);
            if (row.Id == null) problems.Add($"{id}: no row in docs/parity.md");
            else if (!Regex.IsMatch(row.Cli, "`[^`]+`")) problems.Add($"{id}: row has no CLI command in backticks");
        }
        Assert.True(problems.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Every_identifier_in_the_table_is_a_known_gui_action()
    {
        var known = GuiActions.All.ToHashSet();
        var unknown = Rows().Select(r => r.Id).Where(id => !known.Contains(id)).Distinct().ToList();
        Assert.True(unknown.Count == 0, "In docs/parity.md but not in GuiActions.All: " + string.Join(", ", unknown));
    }

    [Fact]
    public void Identifiers_are_unique_and_all_constants_are_listed()
    {
        Assert.Equal(GuiActions.All.Count, GuiActions.All.Distinct().Count());
        var constants = typeof(GuiActions).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.Empty(constants.Except(GuiActions.All));
    }
}
