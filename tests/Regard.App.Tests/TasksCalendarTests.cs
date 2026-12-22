using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.Core.Search; // TextFold: the one in Core (the App's own copy was removed)

namespace Regard.App.Tests;

public class SupportTests
{
    [Fact]
    public void Fold_ignores_case_umlauts_and_eszett()
    {
        Assert.Equal(TextFold.Fold("Müller"), TextFold.Fold("MUELLER"));
        Assert.Equal(TextFold.Fold("Straße"), TextFold.Fold("strasse"));
        Assert.Equal("", TextFold.Fold(null));
    }

    [Fact]
    public void L10n_reads_the_german_resources_and_marks_unknown_keys()
    {
        Assert.Equal("Firma", L10n.Get("Contacts.Col.Company"));
        Assert.Equal("[No.Such.Key]", L10n.Get("No.Such.Key"));
        Assert.Equal("3 Kontakte", L10n.Format("Contacts.Count", 3));
    }

    [Fact]
    public void Every_text_uses_the_du_form_never_sie_or_ihr()
    {
        // The UI speaks to the user with "du" (like Mailgrove). The formal address must not appear anywhere.
        var formal = new System.Text.RegularExpressions.Regex(@"\b(Sie|Ihnen|Ihr|Ihre|Ihren|Ihrem|Ihrer|Ihres)\b");
        foreach (var (key, value) in L10n.All)
            Assert.False(formal.IsMatch(value), $"{key}: {value}");
    }

    [Fact]
    public void Json_file_dictionary_round_trips_and_survives_a_damaged_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "regard-app-tests-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(dir, "window.json");
        try
        {
            var first = new JsonFileDictionary(file);
            first["pos"] = "10,20,1200,800";
            first["max"] = true;
            var second = new JsonFileDictionary(file);
            Assert.Equal("10,20,1200,800", second["pos"]);
            Assert.Equal(true, second["max"]);

            File.WriteAllText(file, "{ not json");
            Assert.Empty(new JsonFileDictionary(file));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
