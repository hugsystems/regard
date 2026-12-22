using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Regard.Localization;

namespace Regard.Core.Demo;

/// <summary>Kind of file the demo generator attaches to a topic (only offers and calculations have one).</summary>
public enum DemoAttachment { None, OfferPdf, CalculationXlsx }

/// <summary>
/// A subject group of the demo data (quote, visit, fault, ...): the subjects and the details/results that fit them.
/// <c>{n}</c> in a subject is replaced by a quote number such as "Q-1234", <c>{c}</c> by the company name.
/// </summary>
public sealed record DemoTopic(string Group, string[] Subjects, string[] Details, DemoAttachment Attachment = DemoAttachment.None, int Weight = 1);

/// <summary>
/// Subject groups per history type, used by the generator and by the tests that check subject/detail consistency. The wording is in the
/// string tables (<c>Demo.Topic.*</c>), so a demo database is in the language that was in effect when it was generated.
/// </summary>
public static class DemoContent
{
    // (type key, topic id, attachment, weight); the texts are Demo.Topic.<type>.<id>.Subjects / .Details (items separated by '|')
    private static readonly (string Type, string Id, DemoAttachment Attachment, int Weight)[] Plan =
    {
        ("call", "quote", DemoAttachment.None, 3), ("call", "followup", DemoAttachment.None, 2), ("call", "appointment", DemoAttachment.None, 2),
        ("call", "delivery", DemoAttachment.None, 3), ("call", "fault", DemoAttachment.None, 2), ("call", "complaint", DemoAttachment.None, 1),
        ("call", "payment", DemoAttachment.None, 1),
        ("email", "quote", DemoAttachment.OfferPdf, 4), ("email", "calculation", DemoAttachment.CalculationXlsx, 2),
        ("email", "order", DemoAttachment.None, 2), ("email", "payment", DemoAttachment.None, 2), ("email", "delivery", DemoAttachment.None, 2),
        ("email", "appointment", DemoAttachment.None, 1), ("email", "technical", DemoAttachment.None, 2),
        ("meeting", "visit", DemoAttachment.None, 4), ("meeting", "quote", DemoAttachment.OfferPdf, 2),
        ("meeting", "calculation", DemoAttachment.CalculationXlsx, 1), ("meeting", "acceptance", DemoAttachment.None, 1),
        ("meeting", "training", DemoAttachment.None, 2), ("meeting", "service", DemoAttachment.None, 1), ("meeting", "fair", DemoAttachment.None, 1),
        ("letter", "quote", DemoAttachment.OfferPdf, 3), ("letter", "contract", DemoAttachment.None, 2),
        ("letter", "reminder", DemoAttachment.None, 1), ("letter", "complaint", DemoAttachment.None, 1),
        ("note", "note", DemoAttachment.None, 1),
        ("task", "quote", DemoAttachment.None, 3), ("task", "documents", DemoAttachment.None, 2), ("task", "spareparts", DemoAttachment.None, 1),
        ("task", "maintenance", DemoAttachment.None, 1),
        ("other", "masterdata", DemoAttachment.None, 1),
    };

    private static readonly ConcurrentDictionary<string, Dictionary<string, DemoTopic[]>> Cache = new();

    private static Dictionary<string, DemoTopic[]> ForCulture() =>
        Cache.GetOrAdd(Loc.Culture.Name, _ => Plan.GroupBy(p => p.Type).ToDictionary(g => g.Key, g => g.Select(p => new DemoTopic(
            p.Id,
            Items($"Demo.Topic.{p.Type}.{p.Id}.Subjects"),
            Items($"Demo.Topic.{p.Type}.{p.Id}.Details"),
            p.Attachment, p.Weight)).ToArray()));

    /// <summary>The items of a table entry that holds several values separated by '|'.</summary>
    internal static string[] Items(string key, char separator = '|') =>
        Loc.Get(key).Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The prefix of a quote number ("Q-" in English, "AN-" in German): "Q-1234".</summary>
    public static string QuotePrefix => Loc.Get("Demo.QuotePrefix");

    /// <summary>Neutral planning notes for open appointments (they fit every subject).</summary>
    public static string[] PlanNotes => Items("Demo.PlanNotes");

    /// <summary>Topics of a history type ("call", "email", ...); the same lists are used for appointments of the same name.</summary>
    public static DemoTopic[] ForType(string type) => ForCulture().TryGetValue(type, out var topics) ? topics : ForCulture()[HistoryTypes.Other];

    /// <summary>The topic that produced <paramref name="subject"/> for <paramref name="type"/> and whose details contain <paramref name="details"/> (null = no details).</summary>
    public static DemoTopic? Find(string type, string subject, string? details)
    {
        foreach (var topic in ForType(type))
        {
            if (!topic.Subjects.Any(s => SubjectPattern(s).IsMatch(subject))) continue;
            if (details != null && !topic.Details.Contains(details)) continue;
            return topic;
        }
        return null;
    }

    public static bool IsConsistent(string type, string subject, string? details) => Find(type, subject, details) != null;

    private static Regex SubjectPattern(string template) =>
        new("^" + Regex.Escape(template).Replace(@"\{n}", Regex.Escape(QuotePrefix) + @"\d+").Replace(@"\{c}", ".+") + "$");
}
