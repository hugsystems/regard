using Regard.App.ViewModels;
using Regard.Core.Models;

namespace Regard.App.Tests;

public class ContactNotesViewModelTests
{
    [Fact]
    public async Task Add_edit_and_delete_a_note()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var contactId = await env.Contacts.CreateAsync(new Contact { Company = "Notizfirma" });
        var vm = new NotesViewModel(env.Notes);

        await vm.LoadAsync(contactId);
        Assert.True(vm.IsEmpty);
        Assert.False(vm.CanAdd);

        vm.NewText = "  Rückruf vereinbart  ";
        Assert.True(vm.CanAdd);
        await vm.AddAsync();
        Assert.Equal("Rückruf vereinbart", vm.Items.Single().Text);
        Assert.Equal("", vm.NewText);

        var item = vm.Items.Single();
        vm.StartEdit(item);
        Assert.True(item.IsEditing);
        Assert.False(item.IsReading);
        item.EditText = "Rückruf am Montag";
        await vm.SaveEditAsync(vm.Items.Single());
        Assert.Equal("Rückruf am Montag", vm.Items.Single().Text);
        Assert.False(vm.Items.Single().IsEditing);

        // Cancelling an edit keeps the text.
        var again = vm.Items.Single();
        vm.StartEdit(again);
        again.EditText = "verworfen";
        vm.CancelEdit(again);
        Assert.Equal("Rückruf am Montag", (await env.Notes.GetForContactAsync(contactId)).Single().Text);

        await vm.DeleteAsync(vm.Items.Single());
        Assert.True(vm.IsEmpty);
        Assert.Empty(await env.Notes.GetForContactAsync(contactId));
    }

    [Fact]
    public async Task Notes_are_listed_newest_first_and_switching_the_contact_reloads()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var a = await env.Contacts.CreateAsync(new Contact { Company = "A" });
        var b = await env.Contacts.CreateAsync(new Contact { Company = "B" });
        await env.Notes.AddAsync(a, "erste");
        await env.Notes.AddAsync(a, "zweite");
        await env.Notes.AddAsync(b, "andere");
        var vm = new NotesViewModel(env.Notes);

        await vm.LoadAsync(a);
        Assert.Equal(["zweite", "erste"], vm.Items.Select(i => i.Text).ToArray());
        await vm.LoadAsync(b);
        Assert.Equal(["andere"], vm.Items.Select(i => i.Text).ToArray());
        await vm.LoadAsync(null);
        Assert.True(vm.IsEmpty);
        Assert.False(vm.CanAdd);
    }

    [Fact]
    public async Task An_empty_edit_is_not_saved()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var id = await env.Contacts.CreateAsync(new Contact { Company = "A" });
        await env.Notes.AddAsync(id, "bleibt");
        var vm = new NotesViewModel(env.Notes);
        await vm.LoadAsync(id);
        var item = vm.Items.Single();
        vm.StartEdit(item);
        item.EditText = "   ";
        await vm.SaveEditAsync(item);
        Assert.Equal("bleibt", (await env.Notes.GetForContactAsync(id)).Single().Text);
    }
}
