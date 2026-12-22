namespace Regard.Cli.Tests;

public class CliDataCareTests
{
    [Fact]
    [CliCommandTest("check")]
    public void Check_reports_score_counts_and_issues_as_json_and_text()
    {
        using var s = new CliSandbox();
        s.AddContact("--last-name", "Vollständig", "--first-name", "Anna", "--status", "CUS", "--phone", "0761 123456", "--email", "anna@example.com",
            "--street", "Weg 1", "--zip", "79100", "--city", "Freiburg");
        var badId = s.AddContact("--last-name", "Luecke");

        var json = s.Json("check");
        Assert.Equal(2, json.GetProperty("contactCount").GetInt32());
        Assert.Equal(1, json.GetProperty("contactsWithIssues").GetInt32());
        Assert.InRange(json.GetProperty("score").GetInt32(), 1, 99);
        Assert.Equal(1, json.GetProperty("counts").GetProperty("missingEmail").GetInt32());
        var issues = json.GetProperty("issues");
        Assert.All(issues.EnumerateArray(), i => Assert.Equal(badId, i.GetProperty("contactId").GetInt64()));
        Assert.Contains(issues.EnumerateArray(), i => i.GetProperty("kind").GetString() == "missingPhone");

        var text = s.Ok("check").Out;
        Assert.Contains("von 100", text);
        Assert.Contains("E-Mail fehlt", text);
        Assert.Contains("Luecke", text);

        var onlyEmail = s.Json("check", "--kind", "missingemail");
        Assert.All(onlyEmail.GetProperty("issues").EnumerateArray(), i => Assert.Equal("missingEmail", i.GetProperty("kind").GetString()));
        Assert.Equal(2, s.Run("check", "--kind", "Quatsch").Code);
        Assert.Equal(2, s.Run("check", "--limit", "-1").Code);
        Assert.Equal(0, s.Run("check", "--limit", "0").Code); // 0 = list every issue
    }

    [Fact]
    [CliCommandTest("duplicates list")]
    public void Duplicates_list_groups_candidates()
    {
        using var s = new CliSandbox();
        Assert.Contains("Keine", s.Ok("duplicates", "list").Out);
        var a = s.AddContact("--company", "Beispiel GmbH", "--zip", "79100");
        var b = s.AddContact("--company", "Beispiel GmbH & Co. KG", "--zip", "79100");
        s.AddContact("--company", "Andere AG", "--zip", "10115");

        var groups = s.Json("duplicates", "list");
        var g = Assert.Single(groups.EnumerateArray());
        Assert.Equal("Gleiche Firma und PLZ", g.GetProperty("reason").GetString());
        Assert.Equal(new[] { a, b }, g.GetProperty("contacts").EnumerateArray().Select(c => c.GetProperty("id").GetInt64()).ToArray());
        Assert.Contains("Gleiche Firma und PLZ", s.Ok("duplicates", "list").Out);
    }

    [Fact]
    [CliCommandTest("contact merge")]
    public void Merge_shows_a_preview_with_exit_3_and_merges_only_with_yes()
    {
        using var s = new CliSandbox();
        var keep = s.AddContact("--company", "Kessler GmbH", "--status", "PRO", "--phone", "0761 111111", "--zip", "79100").ToString();
        var other = s.AddContact("--company", "Kessler GmbH", "--first-name", "Jan", "--last-name", "Kessler", "--status", "CUS", "--email", "jan@kessler.example.org").ToString();

        var preview = s.Run("contact", "merge", keep, other);
        Assert.Equal(3, preview.Code);
        Assert.Contains("Vorschau", preview.Out);
        Assert.Contains("Status", preview.Out);
        Assert.Equal(2, s.Json("contact", "list").GetArrayLength()); // nothing changed

        var previewJson = s.Run("contact", "merge", keep, other, "--json");
        Assert.Equal(3, previewJson.Code);
        var pj = previewJson.Json();
        Assert.False(pj.GetProperty("merged").GetBoolean());
        Assert.True(pj.GetProperty("confirmationRequired").GetBoolean());
        Assert.Equal(11, pj.GetProperty("fields").GetArrayLength());

        var done = s.Json("contact", "merge", keep, other, "--take", "status=" + other, "--take", "first-name=" + other, "--yes");
        Assert.True(done.GetProperty("merged").GetBoolean());
        var shown = s.Json("contact", "show", keep);
        Assert.Equal("CUS", shown.GetProperty("statusCode").GetString());
        Assert.Equal("Jan", shown.GetProperty("firstName").GetString());
        Assert.Equal(2, shown.GetProperty("phones").GetArrayLength() + shown.GetProperty("emails").GetArrayLength());
        Assert.Equal(1, s.Json("contact", "list").GetArrayLength());
        Assert.Equal(1, s.Json("contact", "deleted").GetArrayLength());
        Assert.Contains(s.Json("history", "list", keep).EnumerateArray(), h => h.GetProperty("subject").GetString() == "Kontakte zusammengeführt");
    }

    [Fact]
    public void Merge_input_errors()
    {
        using var s = new CliSandbox();
        var a = s.AddContact("--last-name", "A").ToString();
        var b = s.AddContact("--last-name", "B").ToString();
        Assert.Equal(2, s.Run("contact", "merge", a).Code);                                       // needs a second contact
        Assert.Equal(2, s.Run("contact", "merge", a, a, "--yes").Code);                           // itself
        Assert.Equal(2, s.Run("contact", "merge", a, b, "--take", "quatsch=1", "--yes").Code);    // unknown field
        Assert.Equal(2, s.Run("contact", "merge", a, b, "--take", "company", "--yes").Code);      // not field=id
        Assert.Equal(2, s.Run("contact", "merge", a, b, "--take", "company=999", "--yes").Code);  // source outside the merge
        Assert.Equal(1, s.Run("contact", "merge", a, "999", "--yes").Code);                       // contact does not exist
        Assert.Equal(2, s.Json("contact", "list").GetArrayLength());
    }
}
