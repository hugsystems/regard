using Regard.Core.Data;
using Regard.Localization;

namespace Regard.Core;

/// <summary>
/// The language setting ("system", "en", "de") that lives in <c>&lt;data&gt;\ui-settings.json</c> (key <c>Language</c>, shared with the window), and the
/// order of precedence for the command line: <c>--lang</c> over the environment variable <c>REGARD_LANG</c> over the setting over the
/// Windows display language over English. The window uses the same setting (restart required).
/// </summary>
public static class LanguageSettings
{
    public const string EnvVariable = "REGARD_LANG";

    /// <summary>True for "system", "en", "de" and culture names such as "en-US" or "de-AT".</summary>
    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && (UiLanguage.IsExplicit(value) || value.Trim().Equals(UiLanguage.System, StringComparison.OrdinalIgnoreCase));

    /// <summary>The stored setting; "system" when nothing is stored.</summary>
    public static string Get(string dataDir) => UiLanguage.Normalize(UiSettingsFile.ReadLanguage(dataDir));

    /// <summary>Stores the setting ("system" removes it).</summary>
    /// <exception cref="RegardValidationException">The value is none of system, en, de.</exception>
    public static void Set(string dataDir, string value)
    {
        if (!IsValid(value)) throw RegardValidationException.Of("Language.Error.Value", value);
        var normalized = UiLanguage.Normalize(value);
        UiSettingsFile.WriteLanguage(dataDir, normalized);
    }

    /// <summary>The language to use: the first explicit of command line, environment variable and stored setting, else "system".</summary>
    public static string Choose(string? commandLine, string? environment, string dataDir) =>
        UiLanguage.Choose(commandLine, environment, UiSettingsFile.ReadLanguage(dataDir));
}
