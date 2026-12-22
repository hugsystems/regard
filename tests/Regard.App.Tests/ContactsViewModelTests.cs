using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.Core;
using Regard.Core.Export;
using Regard.Core.Models;
using Regard.Core.Search;

namespace Regard.App.Tests;

public class ContactsViewModelTests
{
    [Fact]
    public async Task Initialize_loads_the_demo_contacts_and_one_chip_per_status()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();

        Assert.True(vm.Rows.Count > 50);
        Assert.Equal((await env.Statuses.ListAsync()).Count, vm.Chips.Count);
        Assert.Equal($"{vm.Rows.Count} Kontakte", vm.CountText);
        Assert.False(vm.HasFilters);
    }

    [Fact]
    public async Task Status_chip_filters_the_list_and_shows_the_filtered_count()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        var total = vm.Rows.Count;

        vm.Chips.First(c => c.Code == StatusCodes.User).IsSelected = true;
        await ContactTestEnv.WaitForAsync(() => vm.Rows.Count < total);
        Assert.All(vm.Rows, r => Assert.Equal(StatusCodes.User, r.StatusCode));
        Assert.Equal($"{vm.Rows.Count} von {total} Kontakten", vm.CountText);
        Assert.True(vm.HasFilters);

        vm.ClearFilters();
        await ContactTestEnv.WaitForAsync(() => vm.Rows.Count == total);
        Assert.False(vm.HasFilters);
    }

    [Fact]
    public async Task Zip_begins_with_condition_finds_all_777xx_and_the_chip_can_be_removed()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        var total = vm.Rows.Count;

        await vm.AddConditionAsync(ContactField.Plz, ConditionOperator.BeginsWith, "777");
        Assert.NotEmpty(vm.Rows);
        Assert.True(vm.Rows.Count < total);
        Assert.All(vm.Rows, r => Assert.StartsWith("777", r.Zip));
        Assert.Equal("PLZ beginnt mit 777", vm.Conditions.Single().Text);

        // A condition without a value (except "ist leer") filters nothing and adds no chip.
        await vm.AddConditionAsync(ContactField.Ort, ConditionOperator.Contains, "  ");
        Assert.Single(vm.Conditions);

        await vm.RemoveConditionAsync(vm.Conditions.Single());
        Assert.Equal(total, vm.Rows.Count);
    }

    [Fact]
    public async Task Conditions_combine_with_status_and_empty_operator_works()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();

        await vm.AddConditionAsync(ContactField.Plz, ConditionOperator.BeginsWith, "777");
        var zipOnly = vm.Rows.Count;
        await vm.AddConditionAsync(ContactField.Status, ConditionOperator.Equals, "Kunde");
        Assert.True(vm.Rows.Count <= zipOnly);
        Assert.All(vm.Rows, r => Assert.Equal("Kunde", r.StatusLabel));
        Assert.Equal("Status ist Kunde", vm.Conditions[1].Text);

        vm.ClearFilters();
        await ContactTestEnv.WaitForAsync(() => vm.Conditions.Count == 0);
        await vm.AddConditionAsync(ContactField.Telefon, ConditionOperator.IsEmpty, null);
        Assert.Equal("Telefon ist leer", vm.Conditions.Single().Text);
        Assert.All(vm.Rows, r => Assert.True(string.IsNullOrEmpty(r.MainPhone)));
    }

    [Fact]
    public async Task Quick_search_is_debounced_and_umlaut_tolerant()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        var total = vm.Rows.Count;

        vm.SearchText = "kessler";
        await ContactTestEnv.WaitForAsync(() => vm.Rows.Count > 0 && vm.Rows.Count < total);
        Assert.All(vm.Rows, r => Assert.Contains("kessler", (r.Company + " " + r.DisplayName).ToLowerInvariant() + " " + r.City + r.Zip + r.MainEmail + r.MainPhone, StringComparison.OrdinalIgnoreCase) );

        vm.SearchText = "zzzzzz";
        await ContactTestEnv.WaitForAsync(() => vm.Rows.Count == 0);
        Assert.Equal($"0 von {total} Kontakten", vm.CountText);
    }

    [Fact]
    public async Task SortBy_flips_the_direction_on_the_same_column_and_starts_ascending_on_a_new_one()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();

        vm.SortBy(ContactSortColumn.City);
        Assert.Equal(ContactSortColumn.City, vm.SortColumn);
        Assert.False(vm.SortDescending);
        vm.SortBy(ContactSortColumn.City);
        Assert.True(vm.SortDescending);
        vm.SortBy(ContactSortColumn.Zip);
        Assert.False(vm.SortDescending);
        await ContactTestEnv.WaitForAsync(() => vm.Rows.Select(r => r.Zip).Where(z => !string.IsNullOrEmpty(z)).SequenceEqual(
            vm.Rows.Select(r => r.Zip).Where(z => !string.IsNullOrEmpty(z)).OrderBy(z => z, StringComparer.Ordinal)));
    }

    [Fact]
    public async Task Selecting_a_contact_fills_the_overview_and_empty_values_show_a_dash()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        var row = vm.Rows.First(r => !string.IsNullOrEmpty(r.Company));
        vm.Selected = row;
        await ContactTestEnv.WaitForAsync(() => vm.OverviewLines.Count > 0);

        Assert.True(vm.HasSelection);
        var company = vm.OverviewLines.Single(l => l.Label == "Firma");
        Assert.Equal(row.Company, company.Values.Single().Text);
        Assert.Contains(vm.OverviewLines, l => l.Label == "E-Mail");
        // Every line has at least one value; "nothing" is shown as the dash, never as an empty text.
        Assert.All(vm.OverviewLines, l => Assert.All(l.Values, v => Assert.False(string.IsNullOrWhiteSpace(v.Text))));
        Assert.Equal("–", ContactFormat.Dash(""));
        Assert.Equal("–", ContactFormat.Date(null));
    }

    [Fact]
    public async Task Delete_goes_to_the_recycle_bin_with_undo_and_restore()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        var total = vm.Rows.Count;
        var victim = vm.Rows[3];
        vm.Selected = victim;

        await vm.DeleteSelectedAsync();
        Assert.Equal(total - 1, vm.Rows.Count);
        Assert.DoesNotContain(vm.Rows, r => r.Id == victim.Id);
        Assert.True(vm.HasUndo);
        Assert.Contains("Papierkorb", vm.UndoMessage);

        // Undo brings it back and selects it.
        await vm.UndoDeleteAsync();
        Assert.Equal(total, vm.Rows.Count);
        Assert.False(vm.HasUndo);
        Assert.Equal(victim.Id, vm.Selected?.Id);

        // Delete again, then restore from the recycle bin view.
        await vm.DeleteSelectedAsync();
        vm.ShowDeleted = true;
        await ContactTestEnv.WaitForAsync(() => vm.Rows.Count == 1);
        Assert.Equal(victim.Id, vm.Rows.Single().Id);
        Assert.Equal("1 gelöschte Kontakte", vm.CountText);
        vm.Selected = vm.Rows[0];
        Assert.False(vm.CanEditSelected);
        await vm.RestoreSelectedAsync();
        Assert.Empty(vm.Rows);
        vm.ShowDeleted = false;
        await ContactTestEnv.WaitForAsync(() => vm.Rows.Count == total);
    }

    [Fact]
    public async Task Saved_search_keeps_filters_and_sort_and_survives_a_restart()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        vm.Chips.First(c => c.Code == StatusCodes.User).IsSelected = true;
        await vm.AddConditionAsync(ContactField.Plz, ConditionOperator.BeginsWith, "7");
        vm.SortBy(ContactSortColumn.City);
        vm.SortBy(ContactSortColumn.City);
        await ContactTestEnv.WaitForAsync(() => vm.SortDescending);
        await vm.RefreshAsync();
        var expected = vm.Rows.Select(r => r.Id).ToList();
        Assert.NotEmpty(expected);

        await vm.SaveCurrentSearchAsync("Anwender Süd");
        Assert.Contains(vm.SavedSearches, s => s.Name == "Anwender Süd");

        // New view model = the app after a restart: the saved search is listed and reproduces the list.
        var again = env.NewViewModel();
        await again.InitializeAsync();
        var saved = Assert.Single(again.SavedSearches, s => s.Name == "Anwender Süd");
        await again.ApplySavedSearchAsync(saved);
        await again.RefreshAsync();
        Assert.Equal(expected, again.Rows.Select(r => r.Id).ToList());
        Assert.True(again.Chips.First(c => c.Code == StatusCodes.User).IsSelected);
        Assert.Equal("PLZ beginnt mit 7", again.Conditions.Single().Text);
        Assert.Equal(ContactSortColumn.City, again.SortColumn);
        Assert.True(again.SortDescending);

        await again.DeleteSavedSearchAsync(saved);
        Assert.DoesNotContain(again.SavedSearches, s => s.Name == "Anwender Süd");
    }

    [Fact]
    public async Task Export_writes_the_current_list_with_the_chosen_columns()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        await vm.AddConditionAsync(ContactField.Plz, ConditionOperator.BeginsWith, "777");
        foreach (var c in vm.ExportColumns) c.IsSelected = c.Column is ExportColumn.Company or ExportColumn.Zip or ExportColumn.LastReached;
        var path = env.TempFile("export.xlsx");

        var count = await vm.ExportAsync(path);

        Assert.Equal(vm.Rows.Count, count);
        using var wb = new ClosedXML.Excel.XLWorkbook(path);
        var ws = wb.Worksheet(1);
        Assert.Equal("Firma", ws.Cell(1, 1).GetString());
        Assert.Equal("PLZ", ws.Cell(1, 2).GetString());
        Assert.Equal("Zuletzt erreicht", ws.Cell(1, 3).GetString());
        Assert.Equal(count + 1, ws.LastRowUsed()!.RowNumber());
        Assert.Equal(3, ws.LastColumnUsed()!.ColumnNumber());
    }

    [Fact]
    public async Task Export_without_a_column_is_refused()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        foreach (var c in vm.ExportColumns) c.IsSelected = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.ExportAsync(env.TempFile("x.xlsx")));
    }

    [Fact]
    public async Task A_new_contact_that_the_filters_hide_clears_the_filters_and_is_selected()
    {
        using var env = await ContactTestEnv.CreateAsync();
        var vm = env.NewViewModel();
        await vm.InitializeAsync();
        await vm.AddConditionAsync(ContactField.Plz, ConditionOperator.BeginsWith, "777");

        var id = await env.Contacts.CreateAsync(new Contact { LastName = "Zuletzt", Company = "Testfirma Neu", StatusCode = StatusCodes.Other });
        await vm.ReloadAfterEditAsync(id);

        Assert.Empty(vm.Conditions);
        Assert.Equal(id, vm.Selected?.Id);
    }
}
