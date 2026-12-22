using System.Globalization;
using Regard.Localization;

namespace Regard.Core;

/// <summary>
/// The words for the language-neutral keys that are stored (history and activity types, priorities, kinds of phones, emails and
/// addresses): <see cref="HistoryType"/> and friends turn a key into the text of the current language, the <c>Parse…</c> methods
/// accept what a person types (the key or the word in English or German) and return the key. An unknown key is shown as it is.
/// </summary>
public static class Labels
{
    public static string HistoryType(string? key) => Word("History.Type.", key);
    public static string ActivityType(string? key) => Word("Activity.Type.", key);
    public static string Priority(string? key) => Word("Priority.", key);
    public static string PhoneKind(string? key) => Word("Phone.Kind.", key);
    public static string EmailKind(string? key) => Word("Email.Kind.", key);
    public static string AddressKind(string? key) => Word("Address.Kind.", key);
    public static string ContactKind(string? key) => Word("Contact.Kind.", key);

    public static string? ParseHistoryType(string? text) => Parse("History.Type.", HistoryTypes.All, text);
    public static string? ParseActivityType(string? text) => Parse("Activity.Type.", ActivityTypes.All, text);
    public static string? ParsePriority(string? text) => Parse("Priority.", Priorities.All, text);
    public static string? ParsePhoneKind(string? text) => Parse("Phone.Kind.", PhoneKinds.All, text);
    public static string? ParseEmailKind(string? text) => Parse("Email.Kind.", EmailKinds.All, text);
    public static string? ParseAddressKind(string? text) => Parse("Address.Kind.", AddressKinds.All, text);

    private static readonly string[] SalutationKeys = ["Mr", "Ms", "Mx"];
    private static readonly string[] CountryKeys = ["Germany"];

    /// <summary>
    /// A built-in salutation (Mr/Ms/Mx or Herr/Frau/Divers) in the language of the UI. Salutations are stored exactly as entered; only the three
    /// built-in words are translated when they are shown, anything else comes back unchanged.
    /// </summary>
    public static string? Salutation(string? stored) => Builtin("Salutation.", SalutationKeys, stored);

    /// <summary>The default country (Germany / Deutschland) in the language of the UI; any other country is shown as stored.</summary>
    public static string? Country(string? stored) => Builtin("Country.", CountryKeys, stored);

    /// <summary>The built-in salutations for a pick list, in the current language. A person may still type anything else.</summary>
    public static IReadOnlyList<string> SalutationChoices() => SalutationKeys.Select(k => Loc.Get("Salutation." + k)).ToList();

    private static string? Builtin(string prefix, string[] keys, string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return stored;
        var text = stored.Trim();
        foreach (var key in keys)
            foreach (var language in Languages)
                if (string.Equals(Loc.Get(prefix + key, language), text, StringComparison.OrdinalIgnoreCase)) return Loc.Get(prefix + key);
        return stored;
    }

    /// <summary>The words of a family in the current language, in the order of <paramref name="keys"/> (for pick lists).</summary>
    public static IReadOnlyList<(string Key, string Label)> Choices(string prefix, IEnumerable<string> keys) =>
        keys.Select(k => (k, Word(prefix, k))).ToList();

    private static string Word(string prefix, string? key)
    {
        if (string.IsNullOrEmpty(key)) return "";
        return Loc.Has(prefix + key) ? Loc.Get(prefix + key) : key;
    }

    private static readonly CultureInfo[] Languages = { CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("de") };

    private static string? Parse(string prefix, IEnumerable<string> keys, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        foreach (var key in keys)
        {
            if (string.Equals(key, t, StringComparison.OrdinalIgnoreCase)) return key;
            foreach (var language in Languages)
                if (string.Equals(Loc.Get(prefix + key, language), t, StringComparison.OrdinalIgnoreCase)) return key;
        }
        return null;
    }
}

/// <summary>
/// The name of a label of a phone number, email address or address as stored in the <c>labels</c> table: a built-in label whose stored
/// text is still the one it was created with shows in the language of the user (like <see cref="StatusLabels"/>), otherwise the stored text.
/// </summary>
public static class LabelNames
{
    private static readonly CultureInfo[] Languages = { CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("de") };

    public static string Display(string category, string? builtinKey, string? storedLabel)
    {
        var stored = storedLabel ?? "";
        if (string.IsNullOrEmpty(builtinKey)) return stored;
        var key = LabelCategories.WordPrefix(category) + builtinKey;
        if (!Loc.Has(key)) return stored;
        foreach (var language in Languages)
            if (string.Equals(Loc.Get(key, language), stored, StringComparison.OrdinalIgnoreCase))
                return Loc.Get(key);
        return stored;
    }

    /// <summary>The words (English and German) a person may type for a built-in label.</summary>
    public static IEnumerable<string> Words(string category, string builtinKey)
    {
        var key = LabelCategories.WordPrefix(category) + builtinKey;
        if (!Loc.Has(key)) yield break;
        foreach (var language in Languages) yield return Loc.Get(key, language);
    }
}

/// <summary>
/// Names of the statuses a new database starts with. Each carries a key (<c>status.builtin_key</c>); as long as the stored label is still
/// the one it was created with, the label is shown in the language of the user. A status the user renamed shows the stored text.
/// </summary>
public static class StatusLabels
{
    public static readonly string[] BuiltinKeys = { "customer", "prospect", "supplier", "partner", "other" };

    private static readonly CultureInfo[] Languages = { CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("de") };

    /// <summary>The label to show: the translated name for a built-in status whose label was not changed, otherwise the stored label.</summary>
    public static string Display(string? builtinKey, string? storedLabel)
    {
        var stored = storedLabel ?? "";
        if (string.IsNullOrEmpty(builtinKey) || !Loc.Has("Status." + builtinKey)) return stored;
        foreach (var language in Languages)
            if (string.Equals(Loc.Get("Status." + builtinKey, language), stored, StringComparison.OrdinalIgnoreCase))
                return Loc.Get("Status." + builtinKey);
        return stored;
    }
}
