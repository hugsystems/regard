namespace Regard.Cli.Tests;

/// <summary>W8: <c>labels …</c> and the label options of the contact commands, and contacts with a single filled field.</summary>
public class LabelCommandTests
{
    private static string[] Keys(System.Text.Json.JsonElement list) =>
        list.EnumerateArray().Select(l => l.GetProperty("key").GetString()!).ToArray();

    [Fact]
    [CliCommandTest("labels list")]
    public void List_shows_the_built_in_labels_per_category_with_the_default()
    {
        using var s = new CliSandbox();
        var all = s.Json("labels", "list");
        Assert.Equal(11, all.GetArrayLength());
        Assert.Equal(["business", "mobile", "fax", "private", "central"], Keys(s.Json("labels", "list", "--category", "phone")));
        Assert.Equal(["business", "private"], Keys(s.Json("labels", "list", "--category", "email")));
        Assert.Equal(["business", "private", "invoice", "delivery"], Keys(s.Json("labels", "list", "--category", "address")));
        var first = all[0];
        Assert.Equal("phone", first.GetProperty("category").GetString());
        Assert.Equal("business", first.GetProperty("builtinKey").GetString());
        Assert.True(first.GetProperty("isDefault").GetBoolean());
        Assert.False(first.GetProperty("hidden").GetBoolean());
        Assert.Equal(0, first.GetProperty("inUse").GetInt32());

        var human = s.Ok("labels", "list", "--category", "phone").Out;   // German by default in these tests
        Assert.Contains("Mobil", human);
        Assert.Contains("Zentrale", human);
        Assert.Equal(2, s.Run("labels", "list", "--category", "fax").Code);
    }

    [Fact]
    [CliCommandTest("labels add")]
    [CliCommandTest("labels rename")]
    [CliCommandTest("labels move")]
    public void Add_rename_and_move()
    {
        using var s = new CliSandbox();
        var added = s.Json("labels", "add", "phone", "Home office");
        Assert.Matches("^custom-[0-9]+$", added.GetProperty("key").GetString());
        Assert.Equal("Home office", added.GetProperty("label").GetString());
        Assert.Equal(2, s.Run("labels", "add", "phone", "home OFFICE").Code);   // exists: a rule of the service, like every validation (exit 2)

        s.Ok("labels", "rename", "phone", "Home office", "Studio");
        Assert.Contains("Studio", s.Json("labels", "list", "--category", "phone").EnumerateArray().Select(l => l.GetProperty("label").GetString()));
        s.Ok("labels", "rename", "phone", "mobile", "Cell");   // a built-in one can be renamed; the key stays
        Assert.Equal("Cell", s.Json("labels", "list", "--category", "phone")[1].GetProperty("label").GetString());
        Assert.Equal("mobile", s.Json("labels", "list", "--category", "phone")[1].GetProperty("key").GetString());

        s.Ok("labels", "move", "phone", "Studio", "--to", "1");
        Assert.Equal(added.GetProperty("key").GetString(), Keys(s.Json("labels", "list", "--category", "phone"))[0]);
    }

    [Fact]
    [CliCommandTest("labels hide")]
    [CliCommandTest("labels unhide")]
    [CliCommandTest("labels default")]
    public void Hide_unhide_and_default()
    {
        using var s = new CliSandbox();
        Assert.Equal(2, s.Run("labels", "hide", "email", "business").Code);   // the default stays visible
        s.Ok("labels", "default", "email", "private");
        s.Ok("labels", "hide", "email", "business");
        var list = s.Json("labels", "list", "--category", "email");
        Assert.True(list[0].GetProperty("hidden").GetBoolean());
        Assert.True(list[1].GetProperty("isDefault").GetBoolean());
        Assert.Equal(2, s.Run("labels", "default", "email", "business").Code);   // hidden: not a default
        s.Ok("labels", "unhide", "email", "business");
        s.Ok("labels", "default", "email", "Geschäft");   // the German word of a built-in label is accepted too
    }

    [Fact]
    [CliCommandTest("labels delete")]
    public void Delete_only_a_user_label_that_nothing_uses()
    {
        using var s = new CliSandbox();
        var key = s.Json("labels", "add", "address", "Warehouse").GetProperty("key").GetString()!;
        s.Ok("labels", "add", "address", "Depot");
        s.AddContact("--last-name", "N", "--street", "Hafen 1", "--address-label", "Warehouse");

        Assert.Equal(3, s.Run("labels", "delete", "address", "Depot").Code);          // needs --yes
        Assert.Equal(2, s.Run("labels", "delete", "address", "Warehouse", "--yes").Code);   // in use
        Assert.Equal(2, s.Run("labels", "delete", "address", "business", "--yes").Code);    // built-in
        s.Ok("labels", "delete", "address", "Depot", "--yes");
        Assert.DoesNotContain("Depot", s.Json("labels", "list", "--category", "address").EnumerateArray().Select(l => l.GetProperty("label").GetString()));
        Assert.Contains(key, Keys(s.Json("labels", "list", "--category", "address")));
    }

    [Fact]
    [CliCommandTest("contact add")]
    public void A_contact_with_only_an_email_can_be_added_and_listed()
    {
        using var s = new CliSandbox();
        var r = s.Json("contact", "add", "--email", "a@example.org");
        Assert.True(r.GetProperty("created").GetBoolean());
        Assert.Equal("a@example.org", r.GetProperty("displayName").GetString());
        var id = r.GetProperty("id").GetInt64();
        var list = s.Json("contact", "list");
        Assert.Equal("a@example.org", list[0].GetProperty("displayName").GetString());
        Assert.Equal("a@example.org", list[0].GetProperty("mainEmail").GetString());
        Assert.Equal("business", list[0].GetProperty("mainEmailKind").GetString());
        Assert.Equal("a@example.org", s.Json("contact", "show", id.ToString()).GetProperty("displayName").GetString());

        s.Language = "en";
        Assert.Contains("a@example.org", s.Ok("contact", "show", id.ToString()).Out);
        var none = s.Run("contact", "add");
        Assert.Equal(2, none.Code);
        Assert.Contains("Fill in at least one field", none.Err);
        s.Language = "de";
        Assert.Contains("Bitte fülle mindestens ein Feld aus", s.Run("contact", "add").Err);
    }

    [Fact]
    [CliCommandTest("contact add")]
    public void New_rows_use_the_default_label_unless_one_is_given()
    {
        using var s = new CliSandbox();
        s.Ok("labels", "default", "email", "private");
        s.Ok("labels", "default", "phone", "mobile");
        var id = s.AddContact("--last-name", "Muster", "--email", "b@example.org", "--phone", "0711 5551234", "--street", "Weg 1");
        var show = s.Json("contact", "show", id.ToString());
        Assert.Equal("private", show.GetProperty("emails")[0].GetProperty("kind").GetString());
        Assert.Equal("mobile", show.GetProperty("phones")[0].GetProperty("kind").GetString());
        Assert.Equal("business", show.GetProperty("addresses")[0].GetProperty("kind").GetString());

        var other = s.AddContact("--last-name", "Zwei", "--email", "c@example.org", "--email-label", "business", "--phone", "0711 1", "--phone-label", "Zentrale");
        show = s.Json("contact", "show", other.ToString());
        Assert.Equal("business", show.GetProperty("emails")[0].GetProperty("kind").GetString());
        Assert.Equal("central", show.GetProperty("phones")[0].GetProperty("kind").GetString());

        var human = s.Ok("contact", "show", id.ToString()).Out;
        Assert.Contains("Privat", human);   // the email address shows its label
        Assert.Contains("Mobil", human);
        Assert.Equal(2, s.Run("contact", "add", "--last-name", "X", "--phone", "1", "--phone-label", "nonsense").Code);
    }

    [Fact]
    [CliCommandTest("phone add")]
    [CliCommandTest("email add")]
    [CliCommandTest("address add")]
    public void Part_commands_take_a_label_or_the_default_and_user_labels()
    {
        using var s = new CliSandbox();
        var id = s.AddContact("--last-name", "Muster");
        var custom = s.Json("labels", "add", "phone", "Home office").GetProperty("key").GetString();
        s.Ok("phone", "add", id.ToString(), "--number", "0711 1", "--label", "Home office");
        s.Ok("phone", "add", id.ToString(), "--number", "0711 2");
        s.Ok("email", "add", id.ToString(), "--address", "d@example.org");
        s.Ok("address", "add", id.ToString(), "--city", "Ulm", "--label", "Rechnung");
        var show = s.Json("contact", "show", id.ToString());
        Assert.Equal(custom, show.GetProperty("phones")[0].GetProperty("kind").GetString());
        Assert.Equal("business", show.GetProperty("phones")[1].GetProperty("kind").GetString());
        Assert.Equal("invoice", show.GetProperty("addresses")[0].GetProperty("kind").GetString());
        Assert.Contains("Home office", s.Ok("contact", "show", id.ToString()).Out);
        // the old option name still works
        s.Ok("phone", "add", id.ToString(), "--number", "0711 3", "--kind", "fax");
    }

    [Fact]
    [CliCommandTest("export xlsx")]
    public void Export_can_include_the_label_columns()
    {
        using var s = new CliSandbox();
        s.AddContact("--last-name", "Muster", "--phone", "0171 1", "--phone-label", "mobile");
        var path = s.OutFile("labels.xlsx");
        s.Ok("export", "xlsx", "--out", path, "--columns", "name,phone,phonelabel");
        using var wb = new ClosedXML.Excel.XLWorkbook(path);
        Assert.Equal("Telefon-Label", wb.Worksheet(1).Cell(1, 3).GetString());
        Assert.Equal("Mobil", wb.Worksheet(1).Cell(2, 3).GetString());
    }
}
