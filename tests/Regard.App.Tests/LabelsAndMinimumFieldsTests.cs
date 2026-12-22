using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Search;
using Regard.Core.Services;

namespace Regard.App.Tests;

/// <summary>W8: one filled field is enough, no field is marked as required, labels are preselected, hideable and extendable in the editor.</summary>
public class ContactEditorMinimumFieldsTests
{
    private static async Task<ContactEditorViewModel> EditorAsync(ContactTestEnv env, Contact? contact = null, bool withLabels = true)
    {
        var labels = new LabelService(env.Db);
        return new ContactEditorViewModel(contact ?? new Contact(), await env.Statuses.ListAsync(), env.Contacts, null, env.Statuses,
            withLabels ? labels : null, withLabels ? await labels.LoadCatalogAsync() : null);
    }

    [Fact]
    public async Task An_empty_form_is_refused_with_one_message_that_names_no_field()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var editor = await EditorAsync(env);
        Assert.Equal("Bitte fülle mindestens ein Feld aus.", editor.Validate());
        Assert.Null(await editor.SaveAsync());
        Assert.True(editor.HasError);
        Assert.Equal("Bitte fülle mindestens ein Feld aus.", editor.Error);
        Assert.Empty(await env.Search.SearchAsync(new ContactQuery()));
    }

    [Fact]
    public async Task Blank_rows_a_status_or_a_job_title_alone_still_count_as_empty()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var editor = await EditorAsync(env);
        editor.StatusCode = StatusCodes.Prospect;
        editor.JobTitle = "Buyer";
        editor.Phones[0].Number = "   ";
        editor.AddTag("vip");
        Assert.NotNull(editor.Validate());
    }

    [Fact]
    public async Task Each_single_field_makes_the_form_valid_and_saves()
    {
        var fills = new Dictionary<string, Action<ContactEditorViewModel>>
        {
            ["first name"] = e => e.FirstName = "Anna",
            ["last name"] = e => e.LastName = "Meier",
            ["company"] = e => e.Company = "Sample Ltd",
            ["phone"] = e => e.Phones[0].Number = "0711 5551234",
            ["email"] = e => e.Emails[0].Address = "a@example.org",
            ["address line"] = e => e.Addresses[0].City = "Berlin",
            ["contact person"] = e => { e.AddPerson(); e.Persons[0].Name = "Eva Beispiel"; },
        };
        foreach (var (name, fill) in fills)
        {
            using var env = await ContactTestEnv.CreateAsync(demo: false);
            var editor = await EditorAsync(env);
            fill(editor);
            Assert.True(editor.Validate() is null, name);
            Assert.NotNull(await editor.SaveAsync());
            Assert.Single(await env.Search.SearchAsync(new ContactQuery()));
        }
    }

    [Fact]
    public async Task A_contact_with_only_an_email_is_listed_by_its_address_and_found_by_search()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var editor = await EditorAsync(env);
        editor.Emails[0].Address = "zoe@example.org";
        var id = await editor.SaveAsync();
        Assert.NotNull(id);

        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        var row = Assert.Single(vm.Rows);
        Assert.Equal("zoe@example.org", row.DisplayName);
        Assert.Equal("zoe@example.org", ContactFormat.Title(row));
        Assert.Equal("business", (await env.Contacts.GetAsync(id!.Value))!.Emails[0].Kind);
    }

    [Fact]
    public void No_text_in_the_editor_marks_a_field_as_required()
    {
        foreach (var language in new[] { "en", "de" })
        {
            var table = L10n.Table(language);
            Assert.DoesNotContain(table, kv => kv.Key.StartsWith("Editor_NameHint", StringComparison.Ordinal));
            Assert.DoesNotContain(table, kv => kv.Key.StartsWith("Editor", StringComparison.Ordinal)
                && (kv.Value.Contains("Required", StringComparison.OrdinalIgnoreCase) || kv.Value.Contains("Erforderlich", StringComparison.OrdinalIgnoreCase)));
        }
        Assert.Equal("Fill in at least one field.", L10n.Get("Editor.NeedOneField", "en"));
        Assert.Equal("Bitte fülle mindestens ein Feld aus.", L10n.Get("Editor.NeedOneField", "de"));
    }

    [Fact]
    public void The_xaml_has_no_required_hint_and_no_required_marker()
    {
        var xaml = File.ReadAllText(Path.Combine(AppDir(), "Views", "ContactEditorDialog.xaml"));
        Assert.DoesNotContain("Editor_NameHint", xaml);
        Assert.DoesNotContain("IsRequired", xaml);
        Assert.DoesNotContain("Asterisk", xaml, StringComparison.OrdinalIgnoreCase);
    }

    private static string AppDir([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Regard.App"));
}

public class ContactEditorLabelTests
{
    private static async Task<ContactEditorViewModel> EditorAsync(ContactTestEnv env, Contact? contact = null)
    {
        var labels = new LabelService(env.Db);
        return new ContactEditorViewModel(contact ?? new Contact(), await env.Statuses.ListAsync(), env.Contacts, null, env.Statuses,
            labels, await labels.LoadCatalogAsync());
    }

    [Fact]
    public async Task New_rows_preselect_the_default_label_of_their_list_and_the_picker_offers_it()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var svc = new LabelService(env.Db);
        await svc.SetDefaultAsync(LabelCategories.Email, "private");
        await svc.SetDefaultAsync(LabelCategories.Phone, "mobile");
        var editor = await EditorAsync(env);

        Assert.Equal("mobile", editor.Phones[0].Kind);
        Assert.Equal("private", editor.Emails[0].Kind);
        Assert.Equal("business", editor.Addresses[0].Kind);
        editor.AddPhone();
        editor.AddEmail();
        editor.AddAddress();
        Assert.Equal("mobile", editor.Phones[1].Kind);
        Assert.Equal("private", editor.Emails[1].Kind);
        Assert.Equal("business", editor.Addresses[1].Kind);

        // the selected key is one of the items the combo shows, with the word of the language
        foreach (var (row, options) in new[] { (editor.Phones[0].Kind, editor.PhoneKindOptions), (editor.Emails[0].Kind, editor.EmailKindOptions), (editor.Addresses[0].Kind, editor.AddressKindOptions) })
            Assert.Contains(options, o => o.Key == row);
        Assert.Equal("Mobil", editor.PhoneKindOptions.Single(o => o.Key == "mobile").Label);
        Assert.Equal(["business", "mobile", "fax", "private", "central"], editor.PhoneKindOptions.Where(o => o.Key != ContactEditorViewModel.NewLabelKey).Select(o => o.Key));
    }

    [Fact]
    public async Task Hidden_labels_are_not_offered_but_a_contact_that_has_one_still_shows_it()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var svc = new LabelService(env.Db);
        var id = await env.Contacts.CreateAsync(new Contact
        {
            LastName = "N", Phones = { new Phone { Kind = "fax", Number = "0711 1" }, new Phone { Kind = "old-key", Number = "0711 2" } },
        });
        await svc.SetHiddenAsync(LabelCategories.Phone, "fax", true);

        var fresh = await EditorAsync(env);
        Assert.DoesNotContain(fresh.PhoneKindOptions, o => o.Key == "fax");

        var editor = await EditorAsync(env, await env.Contacts.GetAsync(id));
        Assert.Contains(editor.PhoneKindOptions, o => o.Key == "fax" && o.Label == "Fax");   // for this contact only
        Assert.Contains(editor.PhoneKindOptions, o => o.Key == "old-key" && o.Label == "old-key");   // unknown keys are shown as they are
        Assert.Equal(["fax", "old-key"], editor.Phones.Select(p => p.Kind));
        Assert.Equal(id, await editor.SaveAsync());
        Assert.Equal(["fax", "old-key"], (await env.Contacts.GetAsync(id))!.Phones.Select(p => p.Kind));
    }

    [Fact]
    public async Task The_last_entry_is_new_label_and_choosing_it_asks_for_a_name_then_creates_and_selects()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var editor = await EditorAsync(env);
        Assert.Equal(ContactEditorViewModel.NewLabelKey, editor.EmailKindOptions[^1].Key);
        Assert.Equal("Neues Label …", editor.EmailKindOptions[^1].Label);

        var asked = new List<(string Category, LabeledEdit Row)>();
        editor.NewLabelRequested += (_, request) => asked.Add((request.Category, request.Row));
        editor.Emails[0].Kind = ContactEditorViewModel.NewLabelKey;        // the user picks "Neues Label …"
        Assert.Single(asked);
        Assert.Equal(LabelCategories.Email, asked[0].Category);
        Assert.Equal("business", editor.Emails[0].Kind);                    // the pseudo entry is never kept

        Assert.Null(await editor.CreateLabelAsync(LabelCategories.Email, "Newsletter", editor.Emails[0]));
        var created = (await new LabelService(env.Db).ListAsync(LabelCategories.Email)).Single(l => l.Label == "Newsletter");
        Assert.Equal(created.Key, editor.Emails[0].Kind);
        Assert.Equal(["Newsletter", "Neues Label …"], editor.EmailKindOptions.Skip(2).Select(o => o.Label));   // before the "new" entry
        editor.AddEmail();
        Assert.Contains(editor.Emails[1].KindOptions, o => o.Key == created.Key);   // the other rows offer it too

        editor.Emails[0].Address = "a@example.org";
        var id = await editor.SaveAsync();
        Assert.Equal(created.Key, (await env.Contacts.GetAsync(id!.Value))!.Emails[0].Kind);
    }

    [Fact]
    public async Task Typing_an_existing_label_selects_it_and_bad_names_report_the_core_message()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var editor = await EditorAsync(env);
        Assert.Null(await editor.CreateLabelAsync(LabelCategories.Phone, "mobil", editor.Phones[0]));
        Assert.Equal("mobile", editor.Phones[0].Kind);
        Assert.Equal(5, (await new LabelService(env.Db).ListAsync(LabelCategories.Phone)).Count);   // nothing new was created

        Assert.Equal("Bitte gib einen Namen für das Label ein.", await editor.CreateLabelAsync(LabelCategories.Phone, "  ", editor.Phones[0]));
        Assert.Contains("höchstens", await editor.CreateLabelAsync(LabelCategories.Phone, new string('x', 50), editor.Phones[0]));
        Assert.Equal("mobile", editor.Phones[0].Kind);
    }

    [Fact]
    public async Task Without_a_label_service_the_editor_uses_the_built_in_labels_and_has_no_new_entry()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var editor = new ContactEditorViewModel(new Contact(), await env.Statuses.ListAsync(), env.Contacts);
        Assert.Equal(["business", "private"], editor.EmailKindOptions.Select(o => o.Key));
        Assert.Equal("business", editor.Emails[0].Kind);
        Assert.Equal("Geschäft", editor.PhoneKindOptions[0].Label);
    }
}

public class SettingsLabelsViewModelTests
{
    private static async Task<(ContactTestEnv Env, SettingsLabelsViewModel Vm)> NewAsync()
    {
        var env = await ContactTestEnv.CreateAsync(demo: false);
        var vm = new SettingsLabelsViewModel(new LabelService(env.Db));
        await vm.LoadAsync();
        return (env, vm);
    }

    [Fact]
    public async Task Lists_the_three_categories_with_the_built_in_labels_and_the_default()
    {
        var (env, vm) = await NewAsync();
        using (env)
        {
            Assert.Equal([LabelCategories.Phone, LabelCategories.Email, LabelCategories.Address], vm.Groups.Select(g => g.Category));
            Assert.Equal(["Telefon", "E-Mail", "Adresse"], vm.Groups.Select(g => g.Title));
            Assert.Equal([5, 2, 4], vm.Groups.Select(g => g.Rows.Count));
            var phone = vm.Groups[0];
            Assert.Equal("Geschäft", phone.Rows[0].Name);
            Assert.True(phone.Rows[0].IsDefault);
            Assert.False(phone.Rows[1].IsDefault);
            Assert.True(phone.Rows[0].IsBuiltin);
            Assert.False(phone.Rows[0].CanMoveUp);
            Assert.True(phone.Rows[0].CanMoveDown);
            Assert.False(phone.Rows[^1].CanMoveDown);
            Assert.All(vm.Groups.SelectMany(g => g.Rows), r => Assert.False(r.CanDelete));   // built-in labels: hide, not delete
        }
    }

    [Fact]
    public async Task Add_creates_a_label_at_the_end_and_clears_the_name_box()
    {
        var (env, vm) = await NewAsync();
        using (env)
        {
            var group = vm.Groups[0];
            group.NewName = "Home office";
            Assert.True(await vm.AddAsync(group));
            Assert.Equal("", vm.Groups[0].NewName);
            Assert.Equal("Home office", vm.Groups[0].Rows[^1].Name);
            Assert.True(vm.Groups[0].Rows[^1].CanDelete);
            Assert.False(vm.Groups[0].Rows[^1].IsBuiltin);
            Assert.Equal("Label „Home office“ angelegt.", vm.Message);
            Assert.False(vm.MessageIsError);

            vm.Groups[0].NewName = "home OFFICE";
            Assert.False(await vm.AddAsync(vm.Groups[0]));
            Assert.True(vm.MessageIsError);
            Assert.Contains("gibt es schon", vm.Message);
            vm.Groups[0].NewName = "";
            Assert.False(await vm.AddAsync(vm.Groups[0]));
            Assert.Equal("Bitte gib einen Namen für das Label ein.", vm.Message);
        }
    }

    [Fact]
    public async Task Rename_stores_the_new_name_and_keeps_the_key()
    {
        var (env, vm) = await NewAsync();
        using (env)
        {
            var row = vm.Groups[0].Rows[1];   // mobile
            row.Name = "Handy";
            Assert.True(row.IsDirty);
            Assert.True(await vm.SaveNameAsync(row));
            var again = vm.Groups[0].Rows[1];
            Assert.Equal("Handy", again.Name);
            Assert.Equal("mobile", again.Key);
            Assert.False(again.IsDirty);

            again.Name = "  ";
            Assert.False(await vm.SaveNameAsync(again));
            Assert.Equal("Handy", vm.Groups[0].Rows[1].Name);   // the box goes back to the stored name
        }
    }

    [Fact]
    public async Task A_built_in_label_that_was_not_renamed_stays_translatable()
    {
        var (env, vm) = await NewAsync();
        using (env)
        {
            var row = vm.Groups[0].Rows[1];
            Assert.Equal("Mobil", row.Name);
            Assert.False(row.IsDirty);
            Assert.True(await vm.SaveNameAsync(row));   // nothing typed: nothing changes
            using var en = Regard.Localization.Loc.Scope("en");
            var list = await new LabelService(env.Db).ListAsync(LabelCategories.Phone);
            Assert.Equal("Mobile", list[1].DisplayLabel);
        }
    }

    [Fact]
    public async Task Move_up_and_down_reorders_the_group()
    {
        var (env, vm) = await NewAsync();
        using (env)
        {
            Assert.True(await vm.MoveAsync(vm.Groups[0].Rows[2], -1));   // fax up
            Assert.Equal(["business", "fax", "mobile", "private", "central"], vm.Groups[0].Rows.Select(r => r.Key));
            Assert.True(await vm.MoveAsync(vm.Groups[0].Rows[0], +1));   // business down
            Assert.Equal(["fax", "business", "mobile", "private", "central"], vm.Groups[0].Rows.Select(r => r.Key));
            Assert.Equal(["business", "private"], vm.Groups[1].Rows.Select(r => r.Key));
        }
    }

    [Fact]
    public async Task Hide_show_default_and_delete_follow_the_core_rules()
    {
        var (env, vm) = await NewAsync();
        using (env)
        {
            // the default cannot be hidden
            var business = vm.Groups[1].Rows[0];
            Assert.True(business.IsDefault);
            Assert.False(business.CanHide);
            Assert.False(await vm.SetHiddenAsync(business, true));
            Assert.True(vm.MessageIsError);

            // choose another default, then hide the old one, then show it again
            Assert.True(await vm.SetDefaultAsync(vm.Groups[1].Rows[1]));
            Assert.True(vm.Groups[1].Rows[1].IsDefault);
            Assert.False(vm.Groups[1].Rows[0].IsDefault);
            Assert.True(await vm.SetHiddenAsync(vm.Groups[1].Rows[0], true));
            Assert.True(vm.Groups[1].Rows[0].Hidden);
            Assert.Equal("Einblenden", vm.Groups[1].Rows[0].HideText);
            Assert.True(await vm.SetHiddenAsync(vm.Groups[1].Rows[0], false));
            Assert.False(vm.Groups[1].Rows[0].Hidden);
            Assert.Equal("Ausblenden", vm.Groups[1].Rows[0].HideText);

            // a label of the user: deleted while unused; in use it can only be hidden
            var group = vm.Groups[2];
            group.NewName = "Warehouse";
            await vm.AddAsync(group);
            group.NewName = "Depot";
            await vm.AddAsync(group);
            var warehouse = vm.Groups[2].Rows.Single(r => r.Name == "Warehouse");
            await env.Contacts.CreateAsync(new Contact { LastName = "N", Addresses = { new Address { Kind = warehouse.Key, City = "Ulm" } } });
            await vm.LoadAsync();
            warehouse = vm.Groups[2].Rows.Single(r => r.Name == "Warehouse");
            Assert.False(warehouse.CanDelete);
            Assert.Equal("1× verwendet", warehouse.UsageText);
            Assert.True(warehouse.CanHide);
            var depot = vm.Groups[2].Rows.Single(r => r.Name == "Depot");
            Assert.True(depot.CanDelete);
            Assert.Equal("nicht verwendet", depot.UsageText);
            Assert.True(await vm.DeleteAsync(depot));
            Assert.DoesNotContain(vm.Groups[2].Rows, r => r.Name == "Depot");
            Assert.False(await vm.DeleteAsync(vm.Groups[2].Rows.Single(r => r.Name == "Warehouse")));   // the service refuses
            Assert.True(vm.MessageIsError);
        }
    }

    [Fact]
    public void The_gui_actions_for_labels_exist()
    {
        foreach (var id in new[] { "settings.labels-add", "settings.labels-rename", "settings.labels-move", "settings.labels-hide", "settings.labels-unhide",
                     "settings.labels-delete", "settings.labels-default", "contacts.label-new" })
            Assert.Contains(id, GuiActions.All);
    }
}

public class NameCellTests
{
    [Fact]
    public void A_contact_without_person_and_company_shows_its_fallback_name_in_the_name_column()
    {
        Assert.Equal("a@example.org", ContactFormat.NameCell("", null, "a@example.org"));
        Assert.Equal("Meier, Anna", ContactFormat.NameCell("Meier, Anna", "Sample Ltd", "Meier, Anna"));
        Assert.Equal("–", ContactFormat.NameCell("", "Sample Ltd", "Sample Ltd"));   // a company without a person keeps the dash
    }
}
