using System.Globalization;
using System.Resources;

namespace Regard.Localization;

/// <summary>
/// Typed access to the shared texts. <see cref="Get(string)"/> reads Messages.resx (English, neutral) or Messages.de.resx.
/// Log files and JSON keys do not use this class: they stay language-neutral.
/// </summary>
public static class Loc
{
    private static readonly ResourceManager Resources = new("Regard.Localization.Resources.Messages", typeof(Loc).Assembly);
    private static CultureInfo? _culture;
    private static readonly AsyncLocal<CultureInfo?> Scoped = new();

    /// <summary>
    /// The language of all texts and the format provider for numbers and dates. Defaults to the Windows display language
    /// (see <see cref="UiLanguage.Resolve"/>); <see cref="Apply"/> sets it from a setting.
    /// </summary>
    public static CultureInfo Culture
    {
        get => Scoped.Value ?? Volatile.Read(ref _culture) ?? UiLanguage.Resolve(null);
        set => Volatile.Write(ref _culture, value);
    }

    /// <summary>Applies a language setting ("en", "de", "system") for this process and makes it the default culture of all threads.</summary>
    public static void Apply(string? setting, CultureInfo? systemUi = null)
    {
        var culture = UiLanguage.Resolve(setting, systemUi);
        Culture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    /// <summary>
    /// Uses the language of <paramref name="setting"/> for the current logical call context only, until the result is disposed.
    /// For tests and for code that renders a text in a given language without touching the process-wide setting.
    /// </summary>
    public static IDisposable Scope(string? setting, CultureInfo? systemUi = null)
    {
        var previous = Scoped.Value;
        Scoped.Value = UiLanguage.Resolve(setting, systemUi);
        return new Restore(() => Scoped.Value = previous);
    }

    private sealed class Restore(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    public static bool IsGerman => UiLanguage.IsGerman(Culture);

    /// <summary>The text for a key in the current language. An unknown key shows as "[key]" instead of crashing.</summary>
    public static string Get(string key) => Resources.GetString(key, Culture) ?? "[" + key + "]";

    /// <summary>The text for a key in an explicit language (tests, "the same text in both languages").</summary>
    public static string Get(string key, CultureInfo culture) => Resources.GetString(key, culture) ?? "[" + key + "]";

    /// <summary>True when the key exists in the neutral (English) table.</summary>
    public static bool Has(string key) => Resources.GetString(key, CultureInfo.InvariantCulture) != null;

    /// <summary>Like <see cref="Get(string)"/> with <c>{0}</c>, <c>{1}</c> placeholders, formatted with the current culture.</summary>
    public static string Format(string key, params object?[] args) => string.Format(Culture, Get(key), args);

    /// <summary>Picks <c>key.One</c> for 1 and <c>key.Other</c> otherwise; <c>{0}</c> is the number, <c>{1}</c>… are the extra arguments.</summary>
    public static string Plural(string key, long count, params object?[] more)
    {
        var args = new object?[more.Length + 1];
        args[0] = count;
        Array.Copy(more, 0, args, 1, more.Length);
        return string.Format(Culture, Get(count == 1 ? key + ".One" : key + ".Other"), args);
    }

    /// <summary>The resource set itself (for the tests that compare the languages).</summary>
    public static ResourceManager Manager => Resources;
}
