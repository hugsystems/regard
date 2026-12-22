namespace Regard.Cli.Tests;

public class ContactCommandTests
{
    [Fact]
    [CliCommandTest("contact add")]
    [CliCommandTest("contact list")]
    [CliCommandTest("contact show")]
    [CliCommandTest("contact edit")]
    [CliCommandTest("contact delete")]
    [CliCommandTest("contact restore")]
    [CliCommandTest("contact deleted")]
    public void Lifecycle_add_list_show_edit_delete_restore()
    {
        using var s = new CliSandbox();
        var id = s.AddContact("--company", "Muster GmbH", "--last-name", "Muster", "--first-name", "Anna", "--zip", "79100", "--city", "Freiburg", "--status", "CUS");

        var list = s.Json("contact", "list");
        Assert.Equal(1, list.GetArrayLength());
        Assert.Equal(id, list[0].GetProperty("id").GetInt64());
        Assert.Equal("Muster GmbH", list[0].GetProperty("company").GetString());
        Assert.Equal("79100", list[0].GetProperty("zip").GetString());

        var show = s.Json("contact", "show", id.ToString());
        Assert.Equal("Anna", show.GetProperty("firstName").GetString());
        Assert.Equal("CUS", show.GetProperty("statusCode").GetString());
        Assert.Equal("Freiburg", show.GetProperty("addresses")[0].GetProperty("city").GetString());

        s.Ok("contact", "edit", id.ToString(), "--city", "Offenburg", "--job-title", "Leitung");
        show = s.Json("contact", "show", id.ToString());
        Assert.Equal("Offenburg", show.GetProperty("addresses")[0].GetProperty("city").GetString());
        Assert.Equal("Leitung", show.GetProperty("jobTitle").GetString());

        // Delete is refused without --yes (exit 2) and changes nothing.
        var refused = s.Run("contact", "delete", id.ToString());
        Assert.Equal(3, refused.Code);
        Assert.Contains("--yes", refused.Err);
        Assert.Equal(1, s.Json("contact", "list").GetArrayLength());

        s.Ok("contact", "delete", id.ToString(), "--yes");
        Assert.Equal(0, s.Json("contact", "list").GetArrayLength());
        var bin = s.Json("contact", "deleted");
        Assert.Equal(id, bin[0].GetProperty("id").GetInt64());

        s.Ok("contact", "restore", id.ToString());
        Assert.Equal(1, s.Json("contact", "list").GetArrayLength());
        Assert.Equal(0, s.Json("contact", "deleted").GetArrayLength());
    }

    [Fact]

    [CliCommandTest("contact edit")]

    [CliCommandTest("contact list")]

    [CliCommandTest("history list")]
    public void Edit_writes_one_history_entry_and_human_output_is_german()
    {
        using var s = new CliSandbox();
        var id = s.AddContact("--last-name", "Beispiel");
        s.Ok("contact", "edit", id.ToString(), "--first-name", "Eva");
        var history = s.Json("history", "list", id.ToString());
        Assert.Equal(1, history.GetArrayLength());
        Assert.Equal("Kontakt geändert", history[0].GetProperty("subject").GetString());

        var text = s.Ok("contact", "list").Out;
        Assert.Contains("Firma", text);
        Assert.Contains("Beispiel, Eva", text);
        Assert.Contains("1 Kontakte", text);
        Assert.Contains("–", text);
    }

    [Fact]

    [CliCommandTest("contact add")]
    public void Add_needs_one_filled_field_and_validates_options()
    {
        using var s = new CliSandbox();
        Assert.Equal(2, s.Run("contact", "add", "--status", "CUS").Code);
        Assert.Equal(2, s.Run("contact", "add", "--last-name", "X", "--status", "NOPE").Code);
        Assert.Equal(2, s.Run("contact", "add", "--last-name", "X", "--bogus", "1").Code);
        Assert.Equal(2, s.Run("contact", "add", "--last-name").Code);
        Assert.Equal(0, s.Json("contact", "list").GetArrayLength());
        Assert.True(s.Json("contact", "add", "--city", "Freiburg").GetProperty("created").GetBoolean());   // one field is enough
    }

    [Fact]

    [CliCommandTest("contact show")]
    public void Missing_contact_is_error_1_and_json_error_object()
    {
        using var s = new CliSandbox();
        var r = s.Run("contact", "show", "999");
        Assert.Equal(1, r.Code);
        Assert.Contains("999", r.Err);

        var j = s.Run("contact", "show", "999", "--json");
        Assert.Equal(1, j.Code);
        Assert.Equal(1, j.Json().GetProperty("exitCode").GetInt32());
        Assert.Contains("999", j.Json().GetProperty("error").GetString());

        Assert.Equal(2, s.Run("contact", "show", "abc").Code);
        Assert.Equal(2, s.Run("contact", "show").Code);
    }

    [Fact]

    [CliCommandTest("contact list")]

    [CliCommandTest("contact search")]
    public void Search_text_where_status_sort()
    {
        using var s = new CliSandbox();
        s.AddContact("--last-name", "Kessler", "--zip", "77712", "--city", "Haslach", "--status", "CUS", "--phone", "07832 111");
        s.AddContact("--company", "Bauer AG", "--zip", "77799", "--city", "Ortenberg", "--status", "PRO");
        s.AddContact("--company", "Fischer KG", "--zip", "79100", "--city", "Freiburg", "--status", "PRO", "--tag", "VIP");

        Assert.Equal(2, s.Json("contact", "list", "--where", "plz^=777").GetArrayLength());
        Assert.Equal(1, s.Json("contact", "list", "--where", "plz^=777", "--status", "PRO").GetArrayLength());
        Assert.Equal(2, s.Json("contact", "list", "--status", "pro").GetArrayLength());
        Assert.Equal(1, s.Json("contact", "list", "--where", "ort==Freiburg").GetArrayLength());
        Assert.Equal(1, s.Json("contact", "list", "--where", "ort~=berg").GetArrayLength());
        Assert.Equal(1, s.Json("contact", "list", "--where", "schlagwort==VIP").GetArrayLength());
        Assert.Equal(2, s.Json("contact", "list", "--where", "telefon?").GetArrayLength());
        Assert.Equal(1, s.Json("contact", "list", "--where", "plz^=777", "--where", "ort^=Has").GetArrayLength());

        Assert.Equal("Kessler", s.Json("contact", "search", "keßler")[0].GetProperty("displayName").GetString());
        Assert.Equal(1, s.Json("contact", "search", "--text", "fischer").GetArrayLength());
        Assert.Equal(1, s.Json("contact", "search", "freib").GetArrayLength());

        var asc = s.Json("contact", "list", "--sort", "plz");
        var desc = s.Json("contact", "list", "--sort", "plz", "--desc");
        Assert.Equal("77712", asc[0].GetProperty("zip").GetString());
        Assert.Equal("79100", desc[0].GetProperty("zip").GetString());

        Assert.Equal(2, s.Run("contact", "list", "--where", "unsinn").Code);
        Assert.Equal(2, s.Run("contact", "list", "--where", "farbe^=rot").Code);
        Assert.Equal(2, s.Run("contact", "list", "--sort", "farbe").Code);
        Assert.Equal(2, s.Run("contact", "list", "--status", "XXX").Code);
    }

    [Fact]

    [CliCommandTest("phone add")]

    [CliCommandTest("phone remove")]

    [CliCommandTest("email add")]

    [CliCommandTest("email remove")]

    [CliCommandTest("address add")]

    [CliCommandTest("address remove")]

    [CliCommandTest("person add")]

    [CliCommandTest("person remove")]

    [CliCommandTest("tag add")]

    [CliCommandTest("tag remove")]

    [CliCommandTest("tag list")]
    public void Phone_email_address_person_tag_add_and_remove()
    {
        using var s = new CliSandbox();
        var id = s.AddContact("--company", "Teile GmbH").ToString();

        s.Ok("phone", "add", id, "--number", "0761 0000-1", "--kind", "mobil");
        s.Ok("phone", "add", id, "--number", "0761 0000-2");
        var c = s.Json("contact", "show", id);
        Assert.Equal(2, c.GetProperty("phones").GetArrayLength());
        Assert.Equal("mobile", c.GetProperty("phones")[0].GetProperty("kind").GetString());
        Assert.Equal(2, s.Run("phone", "add", id, "--number", "1", "--kind", "Telepathie").Code);
        s.Ok("phone", "remove", id, "--number", "0761 0000-1");
        s.Ok("phone", "remove", id, "--index", "1");
        Assert.Equal(0, s.Json("contact", "show", id).GetProperty("phones").GetArrayLength());
        Assert.Equal(1, s.Run("phone", "remove", id, "--index", "1").Code);
        Assert.Equal(2, s.Run("phone", "remove", id).Code);

        s.Ok("email", "add", id, "--address", "info@example.com");
        s.Ok("email", "add", id, "--address", "privat@example.com", "--kind", "Privat");
        Assert.Equal(2, s.Run("email", "add", id, "--address", "kein-at").Code);
        var emailId = s.Json("contact", "show", id).GetProperty("emails")[1].GetProperty("id").GetInt64().ToString();
        s.Ok("email", "remove", id, "--id", emailId);
        s.Ok("email", "remove", id, "--address", "INFO@example.com");
        Assert.Equal(0, s.Json("contact", "show", id).GetProperty("emails").GetArrayLength());

        s.Ok("address", "add", id, "--street", "Weg 1", "--zip", "79100", "--city", "Freiburg", "--kind", "Rechnung");
        Assert.Equal(2, s.Run("address", "add", id).Code);
        Assert.Equal("invoice", s.Json("contact", "show", id).GetProperty("addresses")[0].GetProperty("kind").GetString());
        s.Ok("address", "remove", id, "--index", "1");
        Assert.Equal(0, s.Json("contact", "show", id).GetProperty("addresses").GetArrayLength());

        s.Ok("person", "add", id, "--name", "Paul Beispiel", "--job-title", "Einkauf", "--email", "paul@example.com");
        Assert.Equal("Einkauf", s.Json("contact", "show", id).GetProperty("contactPersons")[0].GetProperty("jobTitle").GetString());
        s.Ok("person", "remove", id, "--name", "paul beispiel");
        Assert.Equal(0, s.Json("contact", "show", id).GetProperty("contactPersons").GetArrayLength());

        s.Ok("tag", "add", id, "--name", "VIP");
        s.Ok("tag", "add", id, "--name", "vip"); // duplicate (ignoring case) is a no-op
        s.Ok("tag", "add", id, "--name", "Roboter");
        var tags = s.Json("tag", "list");
        Assert.Equal(2, tags.GetArrayLength());
        Assert.Equal(1, tags[0].GetProperty("count").GetInt32());
        s.Ok("tag", "remove", id, "--name", "VIP");
        Assert.Equal(1, s.Json("contact", "show", id).GetProperty("tags").GetArrayLength());
        Assert.Equal(1, s.Run("tag", "remove", id, "--name", "VIP").Code);
    }
}
