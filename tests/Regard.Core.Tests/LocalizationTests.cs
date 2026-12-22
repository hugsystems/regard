using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Regard.Localization;

namespace Regard.Core.Tests;

/// <summary>
/// The two string tables (English = neutral, German) in <c>src\Regard.Localization\Resources</c>: same keys, no empty values, same
/// placeholders, every key the code uses exists, and no German literal is left in the code of Core and the command line outside the German table.
/// </summary>
public class LocalizationTests
{
    private static string Repo([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static Dictionary<string, string> Table(string fileName)
    {
        var path = Path.Combine(Repo(), "src", "Regard.Localization", "Resources", fileName);
        Assert.True(File.Exists(path), path);
        return XDocument.Load(path).Root!.Elements("data").ToDictionary(e => (string)e.Attribute("name")!, e => (string?)e.Element("value") ?? "");
    }

    private static Dictionary<string, string> English => Table("Messages.resx");
    private static Dictionary<string, string> German => Table("Messages.de.resx");

    private static IEnumerable<string> SourceFiles(params string[] projects) =>
        projects.SelectMany(p => Directory.EnumerateFiles(Path.Combine(Repo(), "src", p), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    [Fact]
    public void Both_tables_have_the_same_keys()
    {
        var en = English.Keys.ToHashSet();
        var de = German.Keys.ToHashSet();
        Assert.Empty(en.Except(de));
        Assert.Empty(de.Except(en));
    }

    [Fact]
    public void No_value_is_empty()
    {
        Assert.Empty(English.Where(p => string.IsNullOrWhiteSpace(p.Value)).Select(p => p.Key));
        Assert.Empty(German.Where(p => string.IsNullOrWhiteSpace(p.Value)).Select(p => p.Key));
    }

    [Fact]
    public void Placeholders_match_between_the_languages()
    {
        var en = English;
        var bad = new List<string>();
        foreach (var (key, de) in German)
        {
            if (!en.TryGetValue(key, out var e)) continue;
            string P(string t) => string.Join(",", Regex.Matches(t, @"\{(\d+)[^}]*\}").Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x));
            if (P(e) != P(de)) bad.Add($"{key}: en [{P(e)}] de [{P(de)}]");
        }
        Assert.Empty(bad);
    }

    [Fact]
    public void English_texts_contain_no_german_umlauts_except_a_state_name()
    {
        var offenders = English.Where(p => Regex.IsMatch(p.Value, "[äöüÄÖÜß]") && p.Key != "Holiday.Region.BW" && !p.Key.StartsWith("DateInput.Words.")).Select(p => p.Key);
        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_key_the_code_asks_for_exists()
    {
        var keys = English.Keys.ToHashSet();
        var used = new List<(string File, string Key)>();
        var pattern = new Regex(@"(?:Loc\.(?:Get|Format|Plural|Has)|RegardValidationException\.(?:Of|Missing))\(\s*""([A-Za-z0-9_.]+)""");
        foreach (var file in SourceFiles("Regard.Core", "Regard.Cli", "Regard.Localization"))
            foreach (Match m in pattern.Matches(File.ReadAllText(file)))
                used.Add((Path.GetFileName(file), m.Groups[1].Value));
        Assert.True(used.Count > 100, "found only " + used.Count + " uses");
        Assert.Empty(used.Where(u => !u.Key.EndsWith('.') && !keys.Contains(u.Key)).Select(u => $"{u.File}: {u.Key}"));
    }

    [Fact]
    public void Every_stored_key_has_a_word_in_both_languages()
    {
        var missing = new List<string>();
        void Need(string prefix, IEnumerable<string> keys) { foreach (var k in keys) foreach (var t in new[] { English, German }) if (!t.ContainsKey(prefix + k)) missing.Add(prefix + k); }
        Need("History.Type.", HistoryTypes.All);
        Need("Activity.Type.", ActivityTypes.All);
        Need("Priority.", Priorities.All);
        Need("Phone.Kind.", PhoneKinds.All);
        Need("Email.Kind.", EmailKinds.All);
        Need("Address.Kind.", AddressKinds.All);
        Need("Status.", StatusLabels.BuiltinKeys);
        Need("Contact.Kind.", [ContactKinds.Person, ContactKinds.Company]);
        Need("Duplicates.Rule.", [Quality.DuplicateRules.CompanyZip, Quality.DuplicateRules.Email, Quality.DuplicateRules.Phone, Quality.DuplicateRules.NameCity]);
        Assert.Empty(missing);
    }

    [Fact]
    public void Backup_cleanup_summary_names_the_real_default_of_30_days()
    {
        Assert.Equal(30, BackupService.DefaultPreRestoreRetention.TotalDays);
        Assert.Contains("default 30", English["Cli.Summary.backup.cleanup"]);
        Assert.Contains("Standard 30", German["Cli.Summary.backup.cleanup"]);
    }

    // ---------------------------------------------------------------------------------------------------- no German literal in the code

    // files that hold German on purpose: the old German words of migration 7, proper names of the demo people and towns,
    // the legal-form words of company names and the character table of the text folding
    private static readonly string[] Exempt = ["LegacyValues.cs", "DemoNames.cs", "ContactKeys.cs", "TextFold.cs"];

    private static readonly Regex GermanWord = new(
        @"\b(und|oder|nicht|der|die|das|dem|den|ein|eine|einen|wurde|wird|werden|bitte|für|kein|keine|keinen|mit|von|zum|zur|ist|sind|Fehler|Datei|Dateien|Ordner|Kontakt\w*|Sicherung\w*|Termin\w*|Aufgabe\w*|Datenbank|Befehl\w*|Aufruf|Hilfe|Optionen|erlaubt|ungültig\w*|fehlt|gefunden|angelegt|gelöscht|geändert|nichts|Eintrag|Notiz\w*|Verlauf\w*|Anhang|Telefon\w*|Adresse|Papierkorb|Zeitraum|Beginn|Ende|Schlagwort\w*|Firma|PLZ|Ort|Betreff|Erreicht|offen|erledigt|heute|morgen|jetzt|Abgebrochen|Geschäft|Privat|Mobil|Zentrale|Rechnung|Lieferung|Niedrig|Hoch|Anruf|Besprechung|Brief|Sonstiges|ohne|alle|Letztes|Ergebnis|Stunden|Tage|Tagen|Jahre|Zähler|Datenordner|Gruppe|Suche|Hinweis\w*|Anzahl|Farbe|Bezeichnung|Feld|Felder|Wert|Zeile|auf|aus|bei|nach|wenn|auch|noch|schon|gibt|hat|kann|muss|soll|wurden|Einträge|Titel|Anrede|Vorname|Nachname|Abteilung)\b",
        RegexOptions.CultureInvariant);

    private static readonly Regex Literal = new(@"\$?@?""(?:[^""\\\r\n]|\\.)*""|\$?""""""[\s\S]*?""""""", RegexOptions.CultureInvariant);

    [Fact]
    public void No_german_literal_is_left_in_core_and_the_command_line_outside_the_german_table()
    {
        var offenders = new List<string>();
        foreach (var file in SourceFiles("Regard.Core", "Regard.Cli", "Regard.Localization"))
        {
            if (Exempt.Contains(Path.GetFileName(file))) continue;
            var text = Regex.Replace(File.ReadAllText(file), @"/\*[\s\S]*?\*/|//[^\r\n]*", m => new string(' ', 0));   // comments may talk about German
            foreach (Match m in Literal.Matches(text))
            {
                var value = m.Value;
                if (Regex.IsMatch(value, "[äöüÄÖÜß]") || GermanWord.IsMatch(value))
                    offenders.Add($"{Path.GetFileName(file)}: {(value.Length > 100 ? value[..100] : value)}");
            }
        }
        Assert.True(offenders.Count == 0, "German literals outside the German table:\n" + string.Join("\n", offenders));
    }
}
