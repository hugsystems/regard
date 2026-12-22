using ClosedXML.Excel;
using Regard.Cli;

namespace Regard.Cli.Tests;

public class MiscCommandTests
{
    [Fact]
    [CliCommandTest("search saved save")]
    [CliCommandTest("search saved list")]
    [CliCommandTest("search saved run")]
    [CliCommandTest("search saved delete")]
    public void Saved_searches_save_list_run_delete()
    {
        using var s = new CliSandbox();
        s.AddContact("--company", "A GmbH", "--zip", "77701", "--status", "CUS");
        s.AddContact("--company", "B GmbH", "--zip", "77702", "--status", "PAR");
        s.AddContact("--company", "C GmbH", "--zip", "10115", "--status", "CUS");

        var saved = s.Json("search", "saved", "save", "--name", "PLZ 777 Customer", "--status", "CUS", "--where", "plz^=777");
        var id = saved.GetProperty("id").GetInt64().ToString();
        Assert.Equal("CUS", saved.GetProperty("query").GetProperty("statusCodes")[0].GetString());

        var list = s.Json("search", "saved", "list");
        Assert.Equal(1, list.GetArrayLength());
        Assert.Equal("PLZ 777 Customer", list[0].GetProperty("name").GetString());
        Assert.Contains("plz", s.Ok("search", "saved", "list").Out, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(1, s.Json("search", "saved", "run", id).GetArrayLength());
        Assert.Equal(1, s.Json("search", "saved", "run", "plz 777 customer").GetArrayLength()); // by name
        s.Ok("search", "saved", "save", "--name", "PLZ 777 Customer", "--where", "plz^=777"); // same name overwrites
        Assert.Equal(2, s.Json("search", "saved", "run", id).GetArrayLength());
        Assert.Equal(1, s.Json("search", "saved", "list").GetArrayLength());

        Assert.Equal(2, s.Run("search", "saved", "save", "--text", "x").Code);
        Assert.Equal(1, s.Run("search", "saved", "run", "gibt-es-nicht").Code);
        Assert.Equal(3, s.Run("search", "saved", "delete", id).Code);
        s.Ok("search", "saved", "delete", id, "--yes");
        Assert.Equal(0, s.Json("search", "saved", "list").GetArrayLength());
    }

    [Fact]

    [CliCommandTest("export xlsx")]
    public void Export_xlsx_writes_filtered_sorted_rows_with_chosen_columns()
    {
        using var s = new CliSandbox();
        s.AddContact("--company", "Zeta Müller GmbH", "--zip", "77701", "--city", "Löffingen", "--status", "CUS");
        s.AddContact("--company", "Alpha Bäcker KG", "--zip", "77702", "--city", "Köln", "--status", "CUS");
        s.AddContact("--company", "Außen AG", "--zip", "10115", "--city", "Berlin", "--status", "CUS");
        var file = Path.Combine(s.Dir, "out", "liste.xlsx");

        var r = s.Json("export", "xlsx", "--out", file, "--where", "plz^=777", "--sort", "firma", "--columns", "firma,ort");
        Assert.Equal(2, r.GetProperty("rows").GetInt32());

        using var wb = new XLWorkbook(file);
        var ws = wb.Worksheet(1);
        Assert.Equal("Firma", ws.Cell(1, 1).GetString());
        Assert.Equal("Ort", ws.Cell(1, 2).GetString());
        Assert.Equal("Alpha Bäcker KG", ws.Cell(2, 1).GetString());
        Assert.Equal("Löffingen", ws.Cell(3, 2).GetString());
        Assert.True(ws.Cell(4, 1).IsEmpty());

        s.Ok("export", "xlsx", "--out", Path.Combine(s.Dir, "alle.xlsx"));
        using var all = new XLWorkbook(Path.Combine(s.Dir, "alle.xlsx"));
        Assert.Equal(10, all.Worksheet(1).LastColumnUsed()!.ColumnNumber());

        Assert.Equal(2, s.Run("export", "xlsx").Code);
        Assert.Equal(2, s.Run("export", "xlsx", "--out", file, "--columns", "farbe").Code);
    }

    [Fact]

    [CliCommandTest("backup create")]

    [CliCommandTest("backup restore")]
    public void Backup_create_and_restore_with_overwrite_protection()
    {
        using var s = new CliSandbox();
        s.AddContact("--company", "Sicherung GmbH");
        var file = s.NewFile("beleg.txt");
        var aid = s.Json("activity", "add", "--subject", "T", "--start", "2026-05-01").GetProperty("id").GetInt64().ToString();
        s.Ok("attach", "add", "--activity", aid, "--file", file);

        var zip = s.OutFile("regard.zip");
        var created = s.Json("backup", "create", "--out", zip);
        Assert.True(created.GetProperty("bytes").GetInt64() > 0);
        Assert.True(File.Exists(zip));

        // restore into a fresh folder works without flags ...
        var target = Path.Combine(s.Dir, "restored");
        var restore = CliEntryRun("--data-dir", target, "backup", "restore", "--from", zip);
        Assert.Equal(0, restore.Code);
        var count = CliEntryRun("--data-dir", target, "contact", "list", "--json");
        Assert.Equal("Sicherung GmbH", count.Json()[0].GetProperty("company").GetString());
        Assert.Equal(1, CliEntryRun("--data-dir", target, "attach", "list", "--activity", aid, "--json").Json().GetArrayLength());

        // ... into a folder with data it is refused unless --overwrite --yes
        var again = CliEntryRun("--data-dir", target, "backup", "restore", "--from", zip);
        Assert.Equal(1, again.Code);
        Assert.Contains("--overwrite", again.Err);
        Assert.Equal(3, CliEntryRun("--data-dir", target, "backup", "restore", "--from", zip, "--overwrite").Code);
        Assert.Equal(0, CliEntryRun("--data-dir", target, "backup", "restore", "--from", zip, "--overwrite", "--yes").Code);

        Assert.Equal(2, s.Run("backup", "create").Code);
        Assert.Equal(1, CliEntryRun("--data-dir", target, "backup", "restore", "--from", Path.Combine(s.Dir, "nix.zip")).Code);
        Assert.Equal(3, s.Run("backup", "create", "--out", zip).Code); // existing file needs --yes
        Assert.Equal(0, s.Run("backup", "create", "--out", zip, "--yes").Code);
    }

    private static CliResult CliEntryRun(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = CliEntry.Run(args, o, e, new CliEnvironment { GetEnv = name => name == "REGARD_LANG" ? "de" : null });
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return new CliResult(code, o.ToString(), e.ToString());
    }

    [Fact]

    [CliCommandTest("status list")]

    [CliCommandTest("status add")]

    [CliCommandTest("status edit")]

    [CliCommandTest("status delete")]
    public void Status_list_add_edit_delete()
    {
        using var s = new CliSandbox();
        var list = s.Json("status", "list");
        Assert.True(list.GetArrayLength() >= 5);
        Assert.Contains("CUS", s.Ok("status", "list").Out);

        s.Ok("status", "add", "--code", "mes", "--label", "Messekontakt", "--color", "#00838f");
        Assert.Equal(1, s.Run("status", "add", "--code", "MES", "--label", "Doppelt").Code);
        Assert.Equal(2, s.Run("status", "add", "--code", "XYZ", "--label", "Bunt", "--color", "rot").Code);
        var mes = s.Json("status", "list").EnumerateArray().First(x => x.GetProperty("code").GetString() == "MES");
        Assert.Equal("#00838F", mes.GetProperty("color").GetString());

        s.Ok("status", "edit", "MES", "--label", "Messe 2026");
        Assert.Equal(2, s.Run("status", "edit", "MES").Code);
        Assert.Equal(1, s.Run("status", "edit", "NIX", "--label", "x").Code);

        s.AddContact("--last-name", "Messe", "--status", "MES");
        Assert.Equal(1, s.Run("status", "delete", "MES", "--yes").Code); // in use
        Assert.Equal(3, s.Run("status", "delete", "MES").Code);
        s.Ok("contact", "edit", "1", "--status", "");
        s.Ok("status", "delete", "MES", "--yes");
        Assert.DoesNotContain(s.Json("status", "list").EnumerateArray(), x => x.GetProperty("code").GetString() == "MES");
    }

    [Fact]

    [CliCommandTest("stats")]
    public void Stats_reports_counts_and_data_folder()
    {
        using var s = new CliSandbox();
        s.AddContact("--last-name", "Eins", "--status", "CUS");
        s.AddContact("--last-name", "Zwei");
        s.Ok("contact", "delete", "2", "--yes");
        var j = s.Json("stats");
        Assert.Equal(1, j.GetProperty("contacts").GetInt32());
        Assert.Equal(1, j.GetProperty("deletedContacts").GetInt32());
        Assert.Equal(s.Dir, j.GetProperty("dataDir").GetString());
        Assert.False(j.GetProperty("demo").GetBoolean());
        Assert.Contains("Datenordner:", s.Ok("stats").Out);
    }

    [Fact]

    [CliCommandTest("demo reset")]
    public void Demo_reset_only_in_demo_mode_and_regenerates()
    {
        using var s = new CliSandbox();
        Assert.Equal(2, s.Run("demo", "reset", "--yes").Code); // no --demo: never touches real data
        Assert.Equal(3, s.Run("--demo", "demo", "reset").Code); // needs --yes

        var before = s.Json("--demo", "stats").GetProperty("contacts").GetInt32();
        Assert.True(before > 100);
        s.Ok("--demo", "contact", "delete", "1", "--yes");
        Assert.Equal(before - 1, s.Json("--demo", "stats").GetProperty("contacts").GetInt32());

        var r = s.Json("--demo", "demo", "reset", "--yes");
        Assert.True(r.GetProperty("reset").GetBoolean());
        Assert.Equal(before, s.Json("--demo", "stats").GetProperty("contacts").GetInt32());
        Assert.True(s.Json("--demo", "stats").GetProperty("demo").GetBoolean());
    }

    [Fact]
    public void Help_version_and_exit_codes()
    {
        using var s = new CliSandbox();
        var help = s.Run("help");
        Assert.Equal(0, help.Code);
        Assert.Contains("contact list", help.Out);
        Assert.Contains("backup restore", help.Out);

        var one = s.Run("help", "contact", "add");
        Assert.Equal(0, one.Code);
        Assert.Contains("regard contact add", one.Out);
        Assert.Contains("--last-name", one.Out);
        Assert.Equal(0, s.Run("contact", "add", "--help").Code);
        Assert.Equal(0, s.Run("help", "contact").Code);
        Assert.Equal(2, s.Run("help", "gibtsnicht").Code);
        Assert.True(s.Json("help").GetArrayLength() > 40);

        var v = s.Run("--version");
        Assert.Equal(0, v.Code);
        Assert.StartsWith("Regard ", v.Out);
        Assert.Equal("Regard", s.Json("--version").GetProperty("name").GetString());

        Assert.Equal(2, s.Run("gibtsnicht").Code);
        Assert.Equal(2, s.Run("contact").Code);
        Assert.Equal(2, s.Run("contact", "list", "extra").Code);
    }

    [Theory]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--demo" }, false)]
    [InlineData(new[] { "--demo-reset" }, false)]
    [InlineData(new[] { "--demo", "--page", "calendar", "--capture", "x.png" }, false)]
    [InlineData(new[] { "--page", "contacts", "--select", "3" }, false)]
    [InlineData(new[] { "--data-dir", "D:\\x" }, false)]
    [InlineData(new[] { "contact", "list" }, true)]
    [InlineData(new[] { "--demo", "contact", "search", "--text", "kessler", "--json" }, true)]
    [InlineData(new[] { "--json", "tasks" }, true)]
    [InlineData(new[] { "--data-dir", "D:\\x", "stats" }, true)]
    [InlineData(new[] { "help" }, true)]
    [InlineData(new[] { "--help" }, true)]
    [InlineData(new[] { "--version" }, true)]
    [InlineData(new[] { "calendar", "--from", "2026-01-01" }, true)]
    public void IsCliInvocation_recognizes_commands_and_leaves_gui_arguments(string[] args, bool expected)
    {
        Assert.Equal(expected, CliEntry.IsCliInvocation(args));
    }

    [Fact]
    public void Console_prompt_asks_instead_of_refusing_when_input_is_available()
    {
        using var s = new CliSandbox();
        var id = s.AddContact("--last-name", "Frage");

        string Run(string answer, out int code)
        {
            var o = new StringWriter(); var e = new StringWriter();
            code = CliEntry.Run(["--data-dir", s.Dir, "contact", "delete", id.ToString()], o, e,
                new CliEnvironment { GetEnv = name => name == "REGARD_LANG" ? "de" : null, PromptInput = new StringReader(answer) });
            return e.ToString();
        }

        Run("n", out var no);
        Assert.Equal(0, no);
        Assert.Equal(1, s.Json("contact", "list").GetArrayLength());
        var asked = Run("j", out var yes);
        Assert.Equal(0, yes);
        Assert.Contains("[j/N]", asked);
        Assert.Equal(0, s.Json("contact", "list").GetArrayLength());
    }
}
