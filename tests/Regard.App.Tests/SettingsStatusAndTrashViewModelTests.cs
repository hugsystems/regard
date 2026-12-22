using Regard.App.ViewModels;
using Regard.Core;
using Regard.Core.Models;

namespace Regard.App.Tests;

/// <summary>W3 P-D: "Status verwalten" on the settings page and "Endgültig löschen" / "Papierkorb leeren" of the contact page.</summary>
public class SettingsStatusViewModelTests
{
    private static async Task<(ContactTestEnv Env, SettingsStatusViewModel Vm)> NewAsync()
    {
        var env = await ContactTestEnv.CreateAsync(demo: false);
        var vm = new SettingsStatusViewModel(env.Statuses);
        await vm.LoadAsync();
        return (env, vm);
    }

    [Fact]
    public async Task Lists_the_seeded_statuses_with_their_usage()
    {
        var (env, vm) = await NewAsync();
        using (env)
        {
            await env.Contacts.CreateAsync(new Contact { LastName = "A", StatusCode = "CUS" });
            await env.Contacts.CreateAsync(new Contact { LastName = "B", StatusCode = "CUS" });
            await vm.LoadAsync();

            Assert.Equal(5, vm.Items.Count);   // Customer, Prospect, Supplier, Partner, Other
            var anw = vm.Items.Single(i => i.Code == "CUS");
            Assert.Equal(2, anw.ContactCount);
            Assert.False(anw.CanDelete);
            Assert.Equal("2 Kontakte", anw.UsageText);
            var rec = vm.Items.Single(i => i.Code == "OTH");
            Assert.True(rec.CanDelete);
            Assert.Equal("nicht verwendet", rec.UsageText);
        }
    }

    [Fact]
    public async Task Add_creates_a_status_and_shows_the_core_message_for_bad_input()
    {
        var (env, vm) = await NewAsync();
        using (env)
        {
            vm.NewCode = "mes";
            vm.NewLabel = "Messekontakt";
            vm.NewColor = "#00838f";
            Assert.True(await vm.AddAsync());
            Assert.False(vm.MessageIsError);
            Assert.Contains("Messekontakt", vm.Message);   // named by its label, not by the code
            var added = vm.Items.Single(i => i.Code == "MES");
            Assert.Equal("Messekontakt", added.Label);
            Assert.Equal("#00838F", added.Color);
            Assert.Equal("", vm.NewCode);                      // the form is cleared for the next one
            Assert.Equal(SettingsStatusViewModel.DefaultColor, vm.NewColor);
            Assert.Equal(6, added.Sort);                       // appended at the end

            vm.NewCode = "MES";
            vm.NewLabel = "Doppelt";
            Assert.False(await vm.AddAsync());
            Assert.True(vm.MessageIsError);
            Assert.Contains("MES", vm.Message);

            vm.NewCode = "X Y";
            vm.NewLabel = "Leerzeichen";
            Assert.False(await vm.AddAsync());
            Assert.Contains("Buchstaben und Ziffern", vm.Message); // message of StatusService

            vm.NewCode = "NEU";
            vm.NewLabel = "Neu";
            vm.NewColor = "rot";
            Assert.False(await vm.AddAsync());
            Assert.Contains("#RRGGBB", vm.Message);
            Assert.DoesNotContain(await env.Statuses.ListAsync(), s => s.Code == "NEU");
        }
    }

    [Fact]
    public async Task Edit_label_and_color_is_dirty_until_saved()
    {
        var (env, vm) = await NewAsync();
        using (env)
        {
            var row = vm.Items.Single(i => i.Code == "PRO");
            var original = row.Label;   // the translated name of the built-in status
            Assert.Equal("Interessent", original);
            Assert.False(row.IsDirty);
            row.Label = "Großhandel";
            Assert.True(row.IsDirty);
            row.Label = original;
            Assert.False(row.IsDirty);
            Assert.Equal("Prospect", row.ToStatus().Label);   // untouched: the stored English name stays, the status stays translatable

            row.Label = "Großhandel";
            row.Color = "#112233";
            Assert.True(await vm.SaveAsync(row));
            Assert.False(vm.MessageIsError);
            var saved = (await env.Statuses.GetAsync("PRO"))!;
            Assert.Equal(("Großhandel", "#112233"), (saved.Label, saved.Color));
            Assert.False(vm.Items.Single(i => i.Code == "PRO").IsDirty);

            var again = vm.Items.Single(i => i.Code == "PRO");
            again.Color = "grün";
            Assert.False(await vm.SaveAsync(again));
            Assert.True(vm.MessageIsError);
            Assert.Equal("#112233", (await env.Statuses.GetAsync("PRO"))!.Color);

            again.Label = "  ";
            again.Color = "#112233";
            Assert.False(await vm.SaveAsync(again));
            Assert.Contains("Bezeichnung", vm.Message);
        }
    }

    [Fact]
    public async Task Delete_works_for_unused_statuses_and_is_refused_for_used_ones()
    {
        var (env, vm) = await NewAsync();
        using (env)
        {
            await env.Contacts.CreateAsync(new Contact { LastName = "A", StatusCode = "SUP" });
            await vm.LoadAsync();

            Assert.True(await vm.DeleteAsync(vm.Items.Single(i => i.Code == "OTH")));
            Assert.DoesNotContain(vm.Items, i => i.Code == "OTH");
            Assert.Contains("Sonstige", vm.Message);

            Assert.False(await vm.DeleteAsync(vm.Items.Single(i => i.Code == "SUP"))); // the view disables the button, the service still refuses
            Assert.True(vm.MessageIsError);
            Assert.Contains(vm.Items, i => i.Code == "SUP");
        }
    }

    [Fact]
    public async Task Changes_reach_the_contact_page_filter_chips_when_it_is_shown_next()
    {
        var (env, settings) = await NewAsync();
        using (env)
        {
            var contacts = env.NewViewModel();
            await contacts.InitializeAsync();
            Assert.Equal(5, contacts.Chips.Count);
            contacts.Chips.First(c => c.Code == "PRO").IsSelected = true;
            await ContactTestEnv.WaitForAsync(() => contacts.HasFilters);

            settings.NewCode = "MES";
            settings.NewLabel = "Messekontakt";
            Assert.True(await settings.AddAsync());
            Assert.True(await settings.SaveAsync(settings.Items.Single(i => i.Code == "CUS")));

            await contacts.InitializeAsync(); // what the page does when it is navigated to
            Assert.Equal(6, contacts.Chips.Count);
            Assert.Contains(contacts.Chips, c => c.Code == "MES");
            Assert.True(contacts.Chips.Single(c => c.Code == "PRO").IsSelected, "a selected chip stays selected");
        }
    }
}

public class ContactsTrashViewModelTests
{
    private static async Task<(ContactTestEnv Env, ContactsViewModel Vm, long A, long B)> TwoDeletedAsync()
    {
        var env = await ContactTestEnv.CreateAsync(demo: false);
        var a = await env.Contacts.CreateAsync(new Contact { LastName = "Alpha" });
        var b = await env.Contacts.CreateAsync(new Contact { LastName = "Beta" });
        await env.Contacts.CreateAsync(new Contact { LastName = "Lebt" });
        await env.Contacts.DeleteAsync(a);
        await env.Contacts.DeleteAsync(b);
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        vm.ShowDeleted = true;
        await ContactTestEnv.WaitForAsync(() => vm.Rows.Count == 2);
        return (env, vm, a, b);
    }

    [Fact]
    public async Task Purge_selected_removes_only_that_contact_for_good()
    {
        var (env, vm, a, b) = await TwoDeletedAsync();
        using (env)
        {
            vm.Selected = vm.Rows.Single(r => r.Id == a);
            await vm.PurgeSelectedAsync();

            Assert.Null(await env.Contacts.GetAsync(a));
            Assert.NotNull(await env.Contacts.GetAsync(b));
            Assert.Equal(new[] { b }, vm.Rows.Select(r => r.Id).ToArray());
            Assert.Null(vm.Selected);
        }
    }

    [Fact]
    public async Task A_superseded_refresh_waits_for_the_newest_one()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        await env.Contacts.CreateAsync(new Contact { LastName = "Eins" });
        await env.Contacts.CreateAsync(new Contact { LastName = "Zwei" });
        var vm = env.NewViewModel();

        // The first call is replaced by the second one at once. Awaiting only the first must still give the final rows.
        var first = vm.RefreshAsync();
        var second = vm.RefreshAsync();
        await first;
        Assert.Equal(2, vm.Rows.Count);
        await second;
        Assert.Equal(2, vm.Rows.Count);
    }

    [Fact]
    public async Task Purge_selected_is_deterministic_while_other_refreshes_are_running()
    {
        var (env, vm, a, b) = await TwoDeletedAsync();
        using (env)
        {
            for (var i = 0; i < 5; i++)
            {
                if (vm.Rows.All(r => r.Id != a)) break;
                vm.Selected = vm.Rows.Single(r => r.Id == a);
                var noise = vm.RefreshAsync();   // a second refresh in flight, as the debounce produces in the real app
                await vm.PurgeSelectedAsync();
                await noise;
            }
            Assert.Equal(new[] { b }, vm.Rows.Select(r => r.Id).ToArray());
        }
    }

    [Fact]
    public async Task Purge_selected_does_nothing_outside_the_recycle_bin()
    {
        var (env, vm, _, _) = await TwoDeletedAsync();
        using (env)
        {
            vm.ShowDeleted = false;
            await ContactTestEnv.WaitForAsync(() => vm.Rows.Count == 1);
            vm.Selected = vm.Rows[0];
            await vm.PurgeSelectedAsync();
            Assert.NotNull(await env.Contacts.GetAsync(vm.Rows[0].Id));
            Assert.Single(vm.Rows);
        }
    }

    [Fact]
    public async Task Empty_trash_purges_all_deleted_contacts_and_keeps_live_ones()
    {
        var (env, vm, a, b) = await TwoDeletedAsync();
        using (env)
        {
            Assert.Equal(2, await vm.EmptyTrashAsync());
            Assert.Empty(vm.Rows);
            Assert.Null(await env.Contacts.GetAsync(a));
            Assert.Null(await env.Contacts.GetAsync(b));

            vm.ShowDeleted = false;
            await ContactTestEnv.WaitForAsync(() => vm.Rows.Count == 1);
            Assert.Equal("Lebt", vm.Rows[0].DisplayName);
            Assert.Equal(0, await vm.EmptyTrashAsync());
        }
    }
}
