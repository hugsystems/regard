using Regard.App.ViewModels;
using Regard.Core;
using Regard.Core.Models;

namespace Regard.App.Tests;

public class ContactEditorViewModelTests
{
    private static async Task<ContactEditorViewModel> EditorAsync(ContactTestEnv env, Contact? contact = null) =>
        new(contact ?? new Contact(), await env.Statuses.ListAsync(), env.Contacts);

    [Fact]
    public async Task One_filled_field_is_enough_and_an_empty_form_is_refused()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var editor = await EditorAsync(env);
        Assert.Equal("Bitte fülle mindestens ein Feld aus.", editor.Validate());
        Assert.Null(await editor.SaveAsync());
        Assert.True(editor.HasError);

        editor.Company = "Testfirma GmbH";
        Assert.Null(editor.Validate());
        editor.Company = "  ";
        editor.LastName = "Muster";
        Assert.Null(editor.Validate());
        editor.LastName = "";
        editor.FirstName = "Anna";
        Assert.Null(editor.Validate());
    }

    [Fact]
    public async Task A_new_contact_starts_with_one_empty_row_per_list_and_saving_drops_empty_rows()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var editor = await EditorAsync(env);
        Assert.True(editor.IsNew);
        Assert.Single(editor.Phones);
        Assert.Single(editor.Emails);
        Assert.Single(editor.Addresses);

        editor.Company = "Testfirma GmbH";
        editor.StatusCode = StatusCodes.Prospect;
        editor.Phones[0].Number = "0000 555 01";
        editor.AddPhone();                       // stays empty: dropped
        editor.Emails[0].Address = "info@example.com";
        editor.Addresses[0].Zip = "77704";
        editor.Addresses[0].City = "Oberkirch";
        editor.AddPerson();
        editor.Persons[0].Name = "Erika Beispiel";
        editor.AddTag("CNC");
        editor.AddTag("cnc");                    // duplicate (case-insensitive)
        editor.AddTag("");

        var id = await editor.SaveAsync();

        Assert.NotNull(id);
        var saved = (await env.Contacts.GetAsync(id!.Value))!;
        Assert.Equal("Testfirma GmbH", saved.Company);
        Assert.Single(saved.Phones);
        Assert.Single(saved.Emails);
        Assert.Equal("Oberkirch", saved.Addresses.Single().City);
        Assert.Equal("Erika Beispiel", saved.ContactPersons.Single().Name);
        Assert.Equal(["CNC"], saved.Tags);
        Assert.Equal(StatusCodes.Prospect, saved.StatusCode);
    }

    [Fact]
    public async Task Editing_changes_the_contact_and_writes_exactly_one_history_entry()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var id = await env.Contacts.CreateAsync(new Contact
        {
            Company = "Alt GmbH", LastName = "Alt",
            Phones = { new Phone { Number = "0000 1" } },
            Tags = { "alt" },
        });
        var editor = await EditorAsync(env, await env.Contacts.GetAsync(id));
        Assert.False(editor.IsNew);
        Assert.Single(editor.Phones);          // no extra empty rows when editing

        editor.Company = "Neu GmbH";
        editor.FirstName = "Anna";
        editor.Phones[0].Number = "0000 2";
        editor.Phones.Add(new PhoneEdit { Kind = PhoneKinds.Mobile, Number = "0000 3" });
        editor.Tags.Clear();
        editor.AddTag("neu");
        Assert.Equal(id, await editor.SaveAsync());

        var saved = (await env.Contacts.GetAsync(id))!;
        Assert.Equal("Neu GmbH", saved.Company);
        Assert.Equal("Anna", saved.FirstName);
        Assert.Equal(["0000 2", "0000 3"], saved.Phones.Select(p => p.Number).ToArray());
        Assert.Equal(["neu"], saved.Tags);

        var history = await new Regard.Core.Services.HistoryService(env.Db).GetForContactAsync(id);
        Assert.Equal(HistoryTexts.ContactChanged, history.Single().Subject);
    }

    [Fact]
    public async Task Removing_a_row_and_blank_fields_become_null()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var editor = await EditorAsync(env);
        editor.LastName = "Muster";
        editor.Salutation = "   ";
        var contact = editor.ToContact();
        Assert.Null(contact.Salutation);
        Assert.Null(contact.Company);
        Assert.Equal("Muster", contact.LastName);
        editor.Phones.Clear();
        Assert.Empty(editor.ToContact().Phones);
    }
}
