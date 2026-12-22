using System.Text.RegularExpressions;
using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Services;
using Regard.Localization;

namespace Regard.App.Tests;

/// <summary>W9: the polish from the first real test run: contact editor, labels list, English wording.</summary>
public class W9EditorTests
{
    private static async Task<ContactEditorViewModel> EditorAsync(ContactTestEnv env, Contact? contact = null)
    {
        var labels = new LabelService(env.Db);
        return new ContactEditorViewModel(contact ?? new Contact(), await env.Statuses.ListAsync(), env.Contacts, null, env.Statuses,
            labels, await labels.LoadCatalogAsync());
    }

    [Fact]
    public async Task The_status_combo_starts_with_no_status_and_an_empty_choice_saves_without_a_status()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var editor = await EditorAsync(env);
        Assert.Equal(ContactEditorViewModel.NoStatusCode, editor.StatusOptions[0].Code);
        Assert.Equal(L10n.Get("Editor.NoStatus"), editor.StatusOptions[0].Label);
        Assert.Null(editor.StatusCode);                          // a new contact has no status: the combo shows the placeholder

        editor.StatusCode = StatusCodes.Prospect;
        editor.LastName = "Meier";
        editor.StatusCode = ContactEditorViewModel.NoStatusCode;  // the user picks "No status" again
        var id = await editor.SaveAsync();
        Assert.Null((await env.Contacts.GetAsync(id!.Value))!.StatusCode);
    }

    [Fact]
    public async Task The_salutation_is_an_editable_choice_in_the_language_of_the_ui_and_free_text_is_kept()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        using (Loc.Scope("en")) Assert.Equal(["Mr", "Ms", "Mx"], (await EditorAsync(env)).SalutationOptions);
        using (Loc.Scope("de")) Assert.Equal(["Herr", "Frau", "Divers"], (await EditorAsync(env)).SalutationOptions);

        var editor = await EditorAsync(env);
        editor.Salutation = "Dear Sir or Madam";
        editor.LastName = "Meier";
        var id = await editor.SaveAsync();
        Assert.Equal("Dear Sir or Madam", (await env.Contacts.GetAsync(id!.Value))!.Salutation);   // stored as entered
    }

    [Fact]
    public async Task Focus_starts_in_the_first_name_for_a_person_and_in_the_company_for_a_company()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var person = await EditorAsync(env, new Contact { Kind = ContactKinds.Person });
        Assert.Equal(EditorFocus.FirstName, person.InitialFocus);
        var company = await EditorAsync(env, new Contact { Kind = ContactKinds.Company });
        Assert.Equal(EditorFocus.Company, company.InitialFocus);
        company.Kind = ContactKinds.Person;
        Assert.Equal(EditorFocus.FirstName, company.InitialFocus);
    }

    [Fact]
    public void The_name_fields_come_before_the_company_in_the_form_and_the_salutation_is_an_editable_combo()
    {
        var xaml = File.ReadAllText(Path.Combine(AppDir(), "Views", "ContactEditorDialog.xaml"));
        Assert.True(xaml.IndexOf("Editor_FirstName", StringComparison.Ordinal) < xaml.IndexOf("x:Name=\"CompanyBox\"", StringComparison.Ordinal));
        Assert.True(xaml.IndexOf("Editor_LastName", StringComparison.Ordinal) < xaml.IndexOf("x:Name=\"CompanyBox\"", StringComparison.Ordinal));
        Assert.Matches(@"<ComboBox[^>]*x:Uid=""Editor_Salutation""[^>]*IsEditable=""True""|<ComboBox[^>]*IsEditable=""True""[^>]*x:Uid=""Editor_Salutation""", xaml);
        Assert.Equal("No status", L10n.Get("Editor_Status.PlaceholderText", "en"));
        Assert.Equal("Kein Status", L10n.Get("Editor_Status.PlaceholderText", "de"));
        Assert.Equal("No status", L10n.Get("Editor.NoStatus", "en"));
        Assert.Equal("Kein Status", L10n.Get("Editor.NoStatus", "de"));
    }

    private static string AppDir([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Regard.App"));
}

public class W9LabelsListTests
{
    private static LabelEditRow Row(string category, string key, bool builtin, bool isDefault, bool hidden, int uses)
    {
        var entry = new LabelEntry { Category = category, Key = key, Label = key, BuiltinKey = builtin ? key : null, IsDefault = isDefault, Hidden = hidden, Sort = 1 };
        return new LabelEditRow(new LabelUsage(entry, uses), 0, 2);
    }

    [Fact]
    public void A_disabled_button_says_why_in_a_tooltip()
    {
        using var scope = Loc.Scope("en");
        var defaultRow = Row("phone", "business", builtin: true, isDefault: true, hidden: false, uses: 3);
        Assert.False(defaultRow.CanHide);
        Assert.Equal(L10n.Get("Labels.HideDefault"), defaultRow.HideTip);
        Assert.Equal(L10n.Get("Labels.DeleteBuiltin"), defaultRow.DeleteTip);

        var used = Row("phone", "custom-1", builtin: false, isDefault: false, hidden: false, uses: 2);
        Assert.True(used.CanHide);
        Assert.Equal(L10n.Get("Labels.HideTip"), used.HideTip);
        Assert.Equal(L10n.Get("Labels.DeleteBlocked"), used.DeleteTip);

        var unused = Row("phone", "custom-2", builtin: false, isDefault: false, hidden: false, uses: 0);
        Assert.Equal(L10n.Get("Labels.DeleteTip"), unused.DeleteTip);
    }

    [Fact]
    public void A_hidden_label_stays_in_the_list_greyed_with_a_button_to_show_it_again()
    {
        using var scope = Loc.Scope("en");
        var hidden = Row("email", "custom-3", builtin: false, isDefault: false, hidden: true, uses: 1);
        Assert.True(hidden.RowOpacity < 1.0);
        Assert.Equal(1.0, Row("email", "custom-4", false, false, false, 1).RowOpacity);
        Assert.Equal("Show", hidden.HideText);
        Assert.Equal(L10n.Get("Labels.ShowTip"), hidden.HideTip);
        Assert.StartsWith("hidden", hidden.UsageText);
        Assert.True(hidden.CanHide);                              // "Show" is always possible
    }

    [Fact]
    public void Add_is_enabled_only_when_a_name_is_typed()
    {
        var group = new LabelGroup("phone", []);
        Assert.False(group.HasNewName);
        group.NewName = "   ";
        Assert.False(group.HasNewName);
        group.NewName = "Depot";
        Assert.True(group.HasNewName);
        var raised = new List<string?>();
        group.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        group.NewName = "";
        Assert.Contains(nameof(LabelGroup.HasNewName), raised);
    }

    [Fact]
    public void The_default_column_has_a_header_and_no_word_in_every_row()
    {
        foreach (var language in new[] { "en", "de" })
        {
            var table = L10n.Table(language);
            Assert.True(table.ContainsKey("Labels_DefaultHeader.Text"), language);
            Assert.False(table.ContainsKey("Labels_Default.Content"), language);   // the radio buttons are plain
        }
        Assert.Equal("Default", L10n.Get("Labels_DefaultHeader.Text", "en"));
        Assert.Equal("Standard", L10n.Get("Labels_DefaultHeader.Text", "de"));
    }
}

public class W9EnglishWordingTests
{
    private static readonly string[] Banned = ["e-mail", "care hint", "defects", "hint"];

    [Fact]
    public void English_texts_say_email_suggestions_and_issues()
    {
        foreach (var (key, value) in L10n.Table("en"))
            foreach (var word in Banned)
                Assert.False(value.Contains(word, StringComparison.OrdinalIgnoreCase), $"{key}: '{value}' contains '{word}'");
        Assert.Equal("Suggestions", L10n.Get("Quality_TabCare.Text", "en"));
        Assert.Equal("Issues", L10n.Get("Quality_TabIssues.Text", "en"));
        Assert.Equal("Issues ({0})", L10n.Get("Quality.TabIssues", "en"));
        Assert.Equal("Suggestions ({0})", L10n.Get("Quality.TabCare", "en"));
    }

    [Fact]
    public void The_cli_and_the_docs_in_english_say_email_too()
    {
        var english = Loc.Manager.GetResourceSet(System.Globalization.CultureInfo.InvariantCulture, true, true)!;   // Messages.resx: the English table
        foreach (System.Collections.DictionaryEntry entry in english)
            foreach (var word in new[] { "e-mail", "care hint", "defects", "hint" })
                Assert.False(((string)entry.Value!).Contains(word, StringComparison.OrdinalIgnoreCase), $"{entry.Key}: '{entry.Value}' contains '{word}'");
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", ".."));
        foreach (var file in new[] { "README.md", "docs/cli.md", "docs/development.md", "docs/privacy.md", "docs/parity.md", "CONTRIBUTING.md", "SECURITY.md" })
            Assert.DoesNotMatch(new Regex("e-mail", RegexOptions.IgnoreCase), File.ReadAllText(Path.Combine(root, file)));
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string here = "") => here;
}
