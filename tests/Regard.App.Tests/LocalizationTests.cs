using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.Core;
using Regard.Core.Models;
using Regard.Localization;

namespace Regard.App.Tests;

/// <summary>The existing tests expect German texts: the whole test process starts in German. Tests of English texts use <see cref="Loc.Scope"/> or <see cref="L10n.Table"/>.</summary>
internal static class GermanByDefault
{
    [ModuleInitializer]
    internal static void Init() => Loc.Apply("de");
}

/// <summary>English and German UI texts: same keys, no empty values, same placeholders, no German literals in code or XAML.</summary>
public class LocalizationTests
{
    private static string AppDir([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Regard.App"));

    private static IReadOnlyDictionary<string, string> En => L10n.Table("en");
    private static IReadOnlyDictionary<string, string> De => L10n.Table("de");

    [Fact]
    public void Both_languages_have_the_same_keys()
    {
        var onlyEn = En.Keys.Except(De.Keys).OrderBy(k => k).ToList();
        var onlyDe = De.Keys.Except(En.Keys).OrderBy(k => k).ToList();
        Assert.True(onlyEn.Count == 0, "Only in en-US: " + string.Join(", ", onlyEn));
        Assert.True(onlyDe.Count == 0, "Only in de-DE: " + string.Join(", ", onlyDe));
        Assert.True(En.Count > 400);
    }

    [Fact]
    public void No_value_is_empty()
    {
        var empty = En.Concat(De).Where(kv => string.IsNullOrWhiteSpace(kv.Value)).Select(kv => kv.Key).Distinct().ToList();
        Assert.True(empty.Count == 0, "Empty values: " + string.Join(", ", empty));
    }

    private static string Placeholders(string text) =>
        string.Join(",", Regex.Matches(text, @"\{(\d+)\}").Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x));

    [Fact]
    public void Placeholders_match_between_the_languages()
    {
        var bad = En.Where(kv => De.TryGetValue(kv.Key, out var de) && Placeholders(kv.Value) != Placeholders(de)).Select(kv => kv.Key).ToList();
        Assert.True(bad.Count == 0, "Different placeholders: " + string.Join(", ", bad));
    }

    [Fact]
    public void English_texts_contain_no_german_letters_or_formal_leftovers()
    {
        var bad = En.Where(kv => Regex.IsMatch(kv.Value, "[äöüÄÖÜß]") && !kv.Key.StartsWith("Settings_LangDe") && kv.Key != "Settings_HolidayHint.Text")
            .Select(kv => kv.Key + ": " + kv.Value).ToList();
        Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));
    }

    private static readonly Regex GermanWord = new(@"\b(und|oder|nicht|für|wird|werden|bitte|Kontakt|Kontakte|Speichern|Abbrechen|Löschen|Einstellungen|Datei|Dateien|Strg|Umschalt|Ergebnis|Anruf|Termin|Aufgabe)\b",
        RegexOptions.CultureInvariant);

    /// <summary>Text of a code or XAML file without comments.</summary>
    private static string WithoutComments(string text, bool xaml) =>
        xaml ? Regex.Replace(text, "<!--.*?-->", "", RegexOptions.Singleline)
             : Regex.Replace(text, @"/\*.*?\*/|//[^\r\n]*", "", RegexOptions.Singleline);

    [Fact]
    public void No_german_literals_in_code_or_xaml()
    {
        var found = new List<string>();
        foreach (var file in Directory.GetFiles(AppDir(), "*.*", SearchOption.AllDirectories)
                     .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
        {
            var xaml = file.EndsWith(".xaml");
            var text = WithoutComments(File.ReadAllText(file), xaml);
            // A "literal" is a C# string or a XAML attribute value; resource keys (no space, with dots) and glyph strings are no texts.
            foreach (Match m in Regex.Matches(text, xaml ? "=\"([^\"{}]*)\"" : "\"((?:[^\"\\\\\\r\\n]|\\\\.)*)\""))
            {
                var literal = m.Groups[1].Value;
                if (Regex.IsMatch(literal, "[äöüÄÖÜß]") || (literal.Contains(' ') && GermanWord.IsMatch(literal)) || Regex.IsMatch(literal, @"\b(Strg|Umschalt)\b"))
                    found.Add(Path.GetRelativePath(AppDir(), file) + ": " + literal);
            }
        }
        Assert.True(found.Count == 0, "German literals outside the resw files:" + Environment.NewLine + string.Join(Environment.NewLine, found));
    }

    [Fact]
    public void Every_key_used_in_code_exists_in_both_languages()
    {
        var missing = new List<string>();
        foreach (var file in Directory.GetFiles(AppDir(), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), "L10n\\.(?:Get|Format)\\(\\s*\"([^\"]+)\"\\s*[,)]"))
            {
                var key = m.Groups[1].Value;
                if (!En.ContainsKey(key)) missing.Add(Path.GetFileName(file) + " (en): " + key);
                if (!De.ContainsKey(key)) missing.Add(Path.GetFileName(file) + " (de): " + key);
            }
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_xaml_uid_has_a_resource_in_both_languages()
    {
        var missing = new List<string>();
        foreach (var file in Directory.GetFiles(AppDir(), "*.xaml", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), "x:Uid=\"([^\"]+)\""))
                foreach (var (name, table) in new[] { ("en", En), ("de", De) })
                    if (!table.Keys.Any(k => k.StartsWith(m.Groups[1].Value + ".", StringComparison.Ordinal))) missing.Add(Path.GetFileName(file) + " (" + name + "): " + m.Groups[1].Value);
        Assert.Empty(missing);
    }

    [Fact]
    public void Language_setting_is_normalised_and_resolved()
    {
        Assert.Equal("en", L10n.Normalize("en-US"));
        Assert.Equal("de", L10n.Normalize("DE"));
        Assert.Equal("system", L10n.Normalize("fr"));
        Assert.Equal("de-DE", UiLanguage.Resolve("de").Name);
        Assert.Equal("en-US", UiLanguage.Resolve("system", CultureInfo.GetCultureInfo("fr-FR")).Name);
    }

    [Fact]
    public void Texts_and_formats_follow_the_scoped_language()
    {
        using (Loc.Scope("en"))
        {
            Assert.Equal("Contacts", L10n.Get("Nav_Contacts.Content"));
            Assert.Equal("12/21/2026", L10n.Date(new DateTime(2026, 12, 21)));
            Assert.Equal("2:30 PM", L10n.Time(new DateTime(2026, 12, 21, 14, 30, 0)));
            Assert.Equal("12HourClock", L10n.PickerClock);
            Assert.Equal("Calls", Labels.ActivityType("call") is "Call" ? "Calls" : "?");
        }
        using (Loc.Scope("de"))
        {
            Assert.Equal("Kontakte", L10n.Get("Nav_Contacts.Content"));
            Assert.Equal("21.12.2026", L10n.Date(new DateTime(2026, 12, 21)));
            Assert.Equal("14:30", L10n.Time(new DateTime(2026, 12, 21, 14, 30, 0)));
            Assert.Equal("24HourClock", L10n.PickerClock);
            Assert.Equal("Anruf", Labels.ActivityType("call"));
        }
    }

    [Fact]
    public void Pick_lists_show_words_and_keep_the_stored_keys()
    {
        using (Loc.Scope("en"))
        {
            var types = Choices.ActivityTypes();
            Assert.Contains(types, c => c.Key == "meeting" && c.Label == "Meeting");
            Assert.Contains(Choices.Priorities(), c => c.Key == "high" && c.Label == "High");
        }
        using (Loc.Scope("de"))
            Assert.Contains(Choices.HistoryTypes(), c => c.Key == "email" && c.Label == "E-Mail");
    }

    [Fact]
    public void Built_in_status_is_shown_in_the_language_until_it_is_renamed()
    {
        var builtin = new Status { Code = "CUS", Label = "Customer", BuiltinKey = "customer" };
        using (Loc.Scope("de")) Assert.Equal("Kunde", builtin.DisplayLabel);
        using (Loc.Scope("en")) Assert.Equal("Customer", builtin.DisplayLabel);
        var renamed = new Status { Code = "CUS", Label = "Key accounts", BuiltinKey = "customer" };
        using (Loc.Scope("de")) Assert.Equal("Key accounts", renamed.DisplayLabel);
    }
}
