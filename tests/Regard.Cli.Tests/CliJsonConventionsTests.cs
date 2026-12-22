using System.Text.Json;

namespace Regard.Cli.Tests;

/// <summary>JSON conventions of docs/cli.md (R3 cli N4), duplicate commands and the date input of the CLI.</summary>
public class CliJsonConventionsTests : IDisposable
{
    private readonly CliSandbox _box = new();
    // Monday 2026-06-15 14:20 (+02:00)
    private readonly FixedTime _clock = new(new DateTimeOffset(2026, 6, 15, 14, 20, 0, TimeSpan.FromHours(2)));

    public CliJsonConventionsTests() => _box.Time = _clock;

    public void Dispose() => _box.Dispose();

    // ---- enums are camelCase everywhere ----

    [Fact]
    [CliCommandTest("check")]
    [CliCommandTest("check ignore")]
    [CliCommandTest("check unignore")]
    public void Check_ignore_and_unignore_use_the_same_camelCase_kind_as_check()
    {
        var id = _box.AddContact("--last-name", "Ohnemail", "--first-name", "Max");
        var check = _box.Json("check", "--limit", "0");
        Assert.Contains(check.GetProperty("issues").EnumerateArray(), i => i.GetProperty("kind").GetString() == "missingEmail");

        Assert.Equal("missingEmail", _box.Json("check", "ignore", id.ToString(), "MissingEmail").GetProperty("kind").GetString());
        Assert.Equal("missingEmail", _box.Json("check", "unignore", id.ToString(), "missingemail").GetProperty("kind").GetString());
    }

    [Fact]
    [CliCommandTest("check")]
    public void Check_counts_keys_and_the_band_are_camelCase_too()
    {
        _box.AddContact("--last-name", "A");
        var j = _box.Json("check");
        var keys = j.GetProperty("counts").EnumerateObject().Select(p => p.Name).ToList();
        Assert.Contains("missingEmail", keys);
        Assert.Contains("noHistoryForYears", keys);
        Assert.All(keys, k => Assert.True(char.IsLower(k[0]), k));
        var band = j.GetProperty("band").GetString()!;
        Assert.True(char.IsLower(band[0]), band);
        Assert.Contains(band, new[] { "veryGood", "good", "fair", "poor" });
    }

    [Fact]
    [CliCommandTest("backup auto")]
    public void Warning_kinds_in_json_are_camelCase()
    {
        var target = _box.OutFile("auto");
        var w = _box.Json("backup", "auto", "--target", target).GetProperty("warnings").EnumerateArray().First();
        Assert.Equal("sameDrive", w.GetProperty("kind").GetString());
    }

    // ---- --limit applies to JSON ----

    [Fact]
    [CliCommandTest("check")]
    public void Limit_applies_to_json_and_without_limit_json_returns_everything()
    {
        for (var i = 0; i < 8; i++) _box.AddContact("--last-name", "Kontakt" + i);   // each has several issues
        var all = _box.Json("check");
        var total = all.GetProperty("issues").GetArrayLength();
        Assert.True(total > 10);
        Assert.Equal(total, all.GetProperty("issueCount").GetInt32());

        var three = _box.Json("check", "--limit", "3");
        Assert.Equal(3, three.GetProperty("issues").GetArrayLength());
        Assert.Equal(total, three.GetProperty("issueCount").GetInt32());   // the total is still reported

        Assert.Equal(total, _box.Json("check", "--limit", "0").GetProperty("issues").GetArrayLength());
    }

    // ---- exit 3 always says so in JSON ----

    [Fact]
    [CliCommandTest("contact delete")]
    public void Every_exit_3_answer_has_confirmationRequired_and_a_message()
    {
        var id = _box.AddContact("--last-name", "Loeschen");
        var del = _box.Run("contact", "delete", id.ToString(), "--json");
        Assert.Equal(3, del.Code);
        AssertConfirmation(del.Json());

        var file = _box.OutFile("x.xlsx");
        _box.Ok("export", "xlsx", "--out", file);
        var overwrite = _box.Run("export", "xlsx", "--out", file, "--json");
        Assert.Equal(3, overwrite.Code);
        AssertConfirmation(overwrite.Json());

        var purge = _box.Run("contact", "purge", "--all", "--json");   // nothing in the bin: no confirmation needed
        Assert.Equal(0, purge.Code);
        _box.Ok("contact", "delete", id.ToString(), "--yes");
        var purgeOne = _box.Run("contact", "purge", id.ToString(), "--json");
        Assert.Equal(3, purgeOne.Code);
        AssertConfirmation(purgeOne.Json());
    }

    private static void AssertConfirmation(JsonElement j)
    {
        Assert.True(j.GetProperty("confirmationRequired").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(j.GetProperty("message").GetString()));
        Assert.Equal(3, j.GetProperty("exitCode").GetInt32());
    }

    [Fact]
    [CliCommandTest("contact merge")]
    public void The_merge_preview_with_exit_3_has_the_same_flag_and_shows_readable_values()
    {
        var a = _box.AddContact("--company", "Alpha GmbH", "--kind", "company");
        var b = _box.AddContact("--last-name", "Beta", "--first-name", "Bo");
        var j = _box.Run("contact", "merge", a.ToString(), b.ToString(), "--json");
        Assert.Equal(3, j.Code);
        var json = j.Json();
        AssertConfirmation(json);
        Assert.False(json.GetProperty("merged").GetBoolean());

        var human = _box.Run("contact", "merge", a.ToString(), b.ToString());
        Assert.Equal(3, human.Code);
        Assert.Contains("\"Firma\"", human.Out);
        Assert.Contains("\"Person\"", human.Out);
        Assert.DoesNotContain("\"company\"", human.Out);
        Assert.DoesNotContain("\"person\"", human.Out);
    }

    // ---- contact show ----

    [Fact]
    [CliCommandTest("contact show")]
    public void Contact_show_json_has_display_name_and_status_label_like_the_list()
    {
        var id = _box.AddContact("--last-name", "Kessler", "--first-name", "Jan", "--company", "Kessler GmbH", "--status", "CUS");
        var show = _box.Json("contact", "show", id.ToString());
        var list = _box.Json("contact", "list").EnumerateArray().Single(c => c.GetProperty("id").GetInt64() == id);
        Assert.Equal(list.GetProperty("displayName").GetString(), show.GetProperty("displayName").GetString());
        Assert.False(string.IsNullOrWhiteSpace(show.GetProperty("displayName").GetString()));
        Assert.Equal("Customer", show.GetProperty("statusLabel").GetString());
        Assert.Equal("Kessler", show.GetProperty("lastName").GetString());   // the contact's own fields are still there
        Assert.True(show.TryGetProperty("phones", out _));

        var noStatus = _box.AddContact("--last-name", "Ohne");
        Assert.Equal(JsonValueKind.Null, _box.Json("contact", "show", noStatus.ToString()).GetProperty("statusLabel").ValueKind);
    }

    // ---- duplicates ----

    [Fact]
    [CliCommandTest("duplicates list")]
    [CliCommandTest("duplicates ignore")]
    [CliCommandTest("duplicates unignore")]
    public void A_duplicate_group_can_be_ignored_listed_with_include_ignored_and_taken_back()
    {
        var a = _box.AddContact("--last-name", "Kern", "--first-name", "Uwe", "--email", "uwe@x.example.org");
        var b = _box.AddContact("--last-name", "Kern", "--first-name", "Uwe", "--email", "uwe@x.example.org");
        Assert.Equal(1, _box.Json("duplicates", "list").GetArrayLength());

        var ignore = _box.Json("duplicates", "ignore", b.ToString(), a.ToString());
        Assert.True(ignore.GetProperty("ignored").GetBoolean());
        Assert.Equal(0, _box.Json("duplicates", "list").GetArrayLength());
        Assert.Contains("Keine möglichen Dubletten", _box.Ok("duplicates", "list").Out);

        var shown = _box.Json("duplicates", "list", "--include-ignored");
        Assert.Equal(1, shown.GetArrayLength());
        Assert.True(shown[0].GetProperty("ignored").GetBoolean());
        Assert.Contains("(ignoriert)", _box.Ok("duplicates", "list", "--include-ignored").Out);

        Assert.True(_box.Json("duplicates", "unignore", a.ToString(), b.ToString()).GetProperty("changed").GetBoolean());
        Assert.False(_box.Json("duplicates", "unignore", a.ToString(), b.ToString()).GetProperty("changed").GetBoolean());
        Assert.Equal(1, _box.Json("duplicates", "list").GetArrayLength());
    }

    [Fact]
    [CliCommandTest("duplicates ignore")]
    public void Ignoring_needs_two_existing_ids()
    {
        var a = _box.AddContact("--last-name", "Eins");
        Assert.Equal(2, _box.Run("duplicates", "ignore", a.ToString()).Code);
        Assert.Equal(2, _box.Run("duplicates", "ignore", a.ToString(), "abc").Code);
        Assert.Equal(1, _box.Run("duplicates", "ignore", a.ToString(), "9999").Code);
    }

    [Fact]
    [CliCommandTest("contact add")]
    public void If_not_exists_creates_a_colleague_of_the_same_company_but_not_the_same_person_again()
    {
        var first = _box.Json("contact", "add", "--last-name", "Schmidt", "--first-name", "Anna", "--company", "Müller Maschinenbau GmbH", "--zip", "70173", "--if-not-exists");
        Assert.True(first.GetProperty("created").GetBoolean());

        var colleague = _box.Json("contact", "add", "--last-name", "Fischer", "--first-name", "Hans", "--company", "Mueller Maschinenbau", "--zip", "70173", "--if-not-exists");
        Assert.True(colleague.GetProperty("created").GetBoolean());   // the review's case: no longer skipped

        var same = _box.Json("contact", "add", "--last-name", "Schmidt", "--first-name", "Anna", "--company", "Müller Maschinenbau GmbH", "--zip", "70173", "--if-not-exists");
        Assert.False(same.GetProperty("created").GetBoolean());
        Assert.Equal(first.GetProperty("id").GetInt64(), same.GetProperty("id").GetInt64());
    }

    // ---- dates ----

    private JsonElement AddActivity(params string[] start) =>
        _box.Json(["activity", "add", "--subject", "Termin", "--type", "Besprechung", .. start]);

    [Theory]
    [InlineData("24.12.26 10:00", "2026-12-24T10:00:00+02:00")]
    [InlineData("24.12.2026 10:00", "2026-12-24T10:00:00+02:00")]
    [InlineData("2026-12-24 10:00", "2026-12-24T10:00:00+02:00")]
    [InlineData("2026-12-24T10:00", "2026-12-24T10:00:00+02:00")]
    [InlineData("morgen 14:30", "2026-06-16T14:30:00+02:00")]
    public void Activity_start_accepts_the_german_and_iso_forms(string start, string expected)
    {
        var j = AddActivity("--start", start);
        Assert.Equal(DateTimeOffset.Parse(expected), DateTimeOffset.Parse(j.GetProperty("start").GetString()!));
    }

    [Theory]
    [CliCommandTest("history add")]
    [InlineData("heute")]
    [InlineData("24.12.26")]
    public void History_date_accepts_words_and_two_digit_years(string date)
    {
        var id = _box.AddContact("--last-name", "H");
        _box.Ok("history", "add", id.ToString(), "--type", "Anruf", "--subject", "x", "--date", date);
    }

    [Fact]
    [CliCommandTest("calendar")]
    public void Calendar_from_and_to_accept_heute_and_morgen()
    {
        _box.Ok("activity", "add", "--subject", "Heute fällig", "--start", "heute 15:00");
        _box.Ok("activity", "add", "--subject", "Morgen", "--start", "morgen 09:00");
        _box.Ok("activity", "add", "--subject", "Später", "--start", "24.12.26 09:00");
        var j = _box.Json("calendar", "--from", "heute", "--to", "morgen");   // both days, nothing from December
        Assert.Equal(2, j.GetArrayLength());
    }

    [Fact]
    [CliCommandTest("activity add")]
    public void An_invalid_date_is_a_usage_error_that_lists_the_formats()
    {
        var r = _box.Run("activity", "add", "--subject", "x", "--start", "gestern");
        Assert.Equal(2, r.Code);
        Assert.Contains("31.01.26", r.Err);
        Assert.Contains("heute", r.Err);
        Assert.Equal(2, _box.Run("activity", "add", "--subject", "x", "--start", "31.02.2026").Code);
    }
}
