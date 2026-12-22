namespace Regard.Cli.Tests;

public class ActivityCommandTests
{
    private static string At(int dayOffset, string time = "09:00") => CliSandbox.Today.AddDays(dayOffset).ToString("yyyy-MM-dd") + "T" + time;

    [Fact]

    [CliCommandTest("activity add")]

    [CliCommandTest("activity list")]

    [CliCommandTest("activity show")]

    [CliCommandTest("activity edit")]

    [CliCommandTest("activity complete")]

    [CliCommandTest("activity delete")]

    [CliCommandTest("history list")]
    public void Activity_lifecycle_add_list_show_edit_complete_delete()
    {
        using var s = new CliSandbox();
        var cid = s.AddContact("--last-name", "Kunde").ToString();
        var add = s.Json("activity", "add", "--type", "anruf", "--subject", "Rückruf", "--start", At(1), "--duration", "30", "--contact", cid, "--priority", "hoch");
        var id = add.GetProperty("id").GetInt64().ToString();
        Assert.Equal("call", add.GetProperty("type").GetString());

        var open = s.Json("activity", "list");
        Assert.Equal(1, open.GetArrayLength());
        Assert.Equal("high", open[0].GetProperty("priority").GetString());
        Assert.Equal(1, s.Json("activity", "list", "--contact", cid).GetArrayLength());
        Assert.Equal(0, s.Json("activity", "list", "--type", "Besprechung").GetArrayLength());

        var show = s.Json("activity", "show", id).GetProperty("activity");
        Assert.Equal("Rückruf", show.GetProperty("subject").GetString());
        Assert.Equal(cid, show.GetProperty("contactIds")[0].GetInt64().ToString());
        var end = DateTimeOffset.Parse(show.GetProperty("end").GetString()!);
        Assert.Equal(30, (end - DateTimeOffset.Parse(show.GetProperty("start").GetString()!)).TotalMinutes);

        s.Ok("activity", "edit", id, "--subject", "Rückruf Angebot", "--location", "Telefon");
        show = s.Json("activity", "show", id).GetProperty("activity");
        Assert.Equal("Rückruf Angebot", show.GetProperty("subject").GetString());
        Assert.Equal("Telefon", show.GetProperty("location").GetString());
        Assert.Equal(2, s.Run("activity", "edit", id).Code);

        s.Ok("activity", "complete", id, "--result", "Angebot angenommen");
        Assert.Equal(0, s.Json("activity", "list").GetArrayLength());
        Assert.Equal(1, s.Json("activity", "list", "--contact", cid, "--done").GetArrayLength());
        Assert.Equal(1, s.Run("activity", "complete", id).Code); // already done

        // T3: the result becomes a history entry
        var history = s.Json("history", "list", cid, "--type", "Anruf");
        Assert.Equal(1, history.GetArrayLength());
        Assert.Equal("Angebot angenommen", history[0].GetProperty("details").GetString());

        var refused = s.Run("activity", "delete", id);
        Assert.Equal(3, refused.Code);
        s.Ok("activity", "delete", id, "--yes");
        Assert.Equal(1, s.Run("activity", "show", id).Code);
    }

    [Fact]

    [CliCommandTest("activity add")]
    public void Add_validates_input()
    {
        using var s = new CliSandbox();
        Assert.Equal(2, s.Run("activity", "add").Code);
        Assert.Equal(2, s.Run("activity", "add", "--subject", "X", "--type", "Party").Code);
        Assert.Equal(2, s.Run("activity", "add", "--subject", "X", "--start", "gestern-ish").Code);
        Assert.Equal(2, s.Run("activity", "add", "--subject", "X", "--start", At(1), "--end", At(0)).Code);
        Assert.Equal(1, s.Run("activity", "add", "--subject", "X", "--contact", "999").Code);
    }

    [Fact]

    [CliCommandTest("tasks")]

    [CliCommandTest("calendar")]

    [CliCommandTest("activity add")]
    public void Tasks_buckets_and_calendar_range()
    {
        using var s = new CliSandbox();
        s.Ok("activity", "add", "--subject", "Alt", "--start", At(-3));
        s.Ok("activity", "add", "--subject", "Heute", "--start", At(0, "23:00"));
        s.Ok("activity", "add", "--subject", "Bald", "--start", At(3));
        s.Ok("activity", "add", "--subject", "Spaeter", "--start", At(30));
        s.Ok("activity", "add", "--subject", "Ganztag", "--start", CliSandbox.Today.AddDays(4).ToString("yyyy-MM-dd"), "--all-day");

        var all = s.Json("tasks");
        Assert.Equal("Alt", all.GetProperty("overdue")[0].GetProperty("subject").GetString());
        Assert.Equal(1, all.GetProperty("today").GetArrayLength());
        Assert.Equal(2, all.GetProperty("week").GetArrayLength());
        Assert.True(all.GetProperty("week")[1].GetProperty("allDay").GetBoolean());

        Assert.Equal(1, s.Json("tasks", "--bucket", "overdue").GetArrayLength());
        Assert.Equal(1, s.Json("tasks", "--bucket", "later").GetArrayLength());
        Assert.Equal(5, s.Json("tasks", "--bucket", "open").GetArrayLength());
        Assert.Equal(2, s.Run("tasks", "--bucket", "gestern").Code);

        var human = s.Ok("tasks").Out;
        Assert.Contains("Überfällig (1):", human);
        Assert.Contains("Heute (1):", human);

        var week = s.Json("calendar", "--from", At(0, "00:00"), "--to", CliSandbox.Today.AddDays(7).ToString("yyyy-MM-dd"));
        Assert.Equal(3, week.GetArrayLength()); // Heute, Bald, Ganztag; neither Alt nor Spaeter
        Assert.Equal(1, s.Json("calendar", "--from", At(-5, "00:00"), "--to", At(-1, "00:00")).GetArrayLength());
        Assert.Equal(2, s.Run("calendar", "--from", At(2), "--to", At(1)).Code);
    }

    [Fact]

    [CliCommandTest("history add")]

    [CliCommandTest("history list")]

    [CliCommandTest("history edit")]

    [CliCommandTest("history delete")]
    public void History_add_edit_delete_and_filter()
    {
        using var s = new CliSandbox();
        var cid = s.AddContact("--last-name", "Verlauf").ToString();
        var h1 = s.Json("history", "add", cid, "--type", "anruf", "--subject", "Erstkontakt", "--details", "nett", "--date", "2026-01-05T10:00");
        s.Ok("history", "add", cid, "--type", "Brief", "--subject", "Angebot", "--date", "2026-02-01");
        Assert.Equal(2, s.Json("history", "list", cid).GetArrayLength());
        Assert.Equal("Angebot", s.Json("history", "list", cid)[0].GetProperty("subject").GetString()); // newest first
        Assert.Equal(1, s.Json("history", "list", cid, "--type", "Anruf").GetArrayLength());

        var id = h1.GetProperty("id").GetInt64().ToString();
        s.Ok("history", "edit", id, "--subject", "Erstkontakt telefonisch", "--type", "Besprechung");
        var entry = s.Json("history", "list", cid, "--type", "Besprechung")[0];
        Assert.Equal("Erstkontakt telefonisch", entry.GetProperty("subject").GetString());

        Assert.Equal(2, s.Run("history", "add", cid, "--type", "Brief").Code);
        Assert.Equal(2, s.Run("history", "add", cid, "--type", "Tweet", "--subject", "x").Code);
        Assert.Equal(3, s.Run("history", "delete", id).Code);
        s.Ok("history", "delete", id, "--yes");
        Assert.Equal(1, s.Json("history", "list", cid).GetArrayLength());
        Assert.Equal(1, s.Run("history", "delete", id, "--yes").Code);
    }

    [Fact]

    [CliCommandTest("note add")]

    [CliCommandTest("note list")]

    [CliCommandTest("note edit")]

    [CliCommandTest("note delete")]
    public void Notes_add_list_edit_delete()
    {
        using var s = new CliSandbox();
        var cid = s.AddContact("--last-name", "Notiz").ToString();
        var nid = s.Json("note", "add", cid, "--text", "Erste Notiz").GetProperty("id").GetInt64().ToString();
        s.Ok("note", "add", cid, "--text", "Zweite");
        Assert.Equal(2, s.Json("note", "list", cid).GetArrayLength());
        s.Ok("note", "edit", nid, "--text", "Erste Notiz, ergänzt");
        Assert.Contains("ergänzt", s.Ok("note", "list", cid).Out);
        Assert.Equal(3, s.Run("note", "delete", nid).Code);
        s.Ok("note", "delete", nid, "--yes");
        Assert.Equal(1, s.Json("note", "list", cid).GetArrayLength());
        Assert.Equal(1, s.Run("note", "edit", nid, "--text", "x").Code);
        Assert.Equal(2, s.Run("note", "add", cid).Code);
    }

    [Fact]

    [CliCommandTest("attach add")]

    [CliCommandTest("attach list")]

    [CliCommandTest("attach open")]

    [CliCommandTest("attach remove")]
    public void Attachments_add_list_open_remove_and_complete_shares_files()
    {
        using var s = new CliSandbox();
        var cid = s.AddContact("--last-name", "Dateien").ToString();
        var aid = s.Json("activity", "add", "--type", "Besprechung", "--subject", "Termin", "--start", At(1), "--contact", cid)
            .GetProperty("id").GetInt64().ToString();
        var file = s.NewFile("angebot.txt", "Inhalt");

        var added = s.Json("attach", "add", "--activity", aid, "--file", file);
        var attId = added.GetProperty("id").GetInt64().ToString();
        Assert.Equal("src-angebot.txt", added.GetProperty("fileName").GetString());
        Assert.True(File.Exists(added.GetProperty("path").GetString()));
        Assert.NotEqual(file, added.GetProperty("path").GetString()); // copied, not linked

        Assert.Equal(1, s.Json("attach", "list", "--activity", aid).GetArrayLength());
        Assert.Equal(2, s.Run("attach", "list").Code);
        Assert.Equal(2, s.Run("attach", "add", "--file", file).Code);
        Assert.Equal(1, s.Run("attach", "add", "--activity", aid, "--file", Path.Combine(s.Dir, "gibt-es-nicht.txt")).Code);

        var open = s.Json("attach", "open", attId);
        Assert.True(open.GetProperty("opened").GetBoolean());
        Assert.Single(s.OpenedFiles);
        var pathOnly = s.Ok("attach", "open", attId, "--path-only").Out.Trim();
        Assert.Equal(s.OpenedFiles[0], pathOnly);
        Assert.Single(s.OpenedFiles);

        // T3: completing shares the attachment with the history entry
        s.Ok("activity", "complete", aid, "--result", "fertig");
        var historyId = s.Json("history", "list", cid, "--type", "Besprechung")[0].GetProperty("id").GetInt64().ToString();
        Assert.Equal(1, s.Json("attach", "list", "--history", historyId).GetArrayLength());
        Assert.Equal(2, s.Json("attach", "list", "--contact", cid).GetArrayLength());

        Assert.Equal(3, s.Run("attach", "remove", attId).Code);
        s.Ok("attach", "remove", attId, "--yes");
        Assert.Equal(1, s.Json("attach", "list", "--contact", cid).GetArrayLength());
        Assert.Equal(1, s.Run("attach", "open", attId).Code);
    }
}
