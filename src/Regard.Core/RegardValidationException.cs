using Regard.Localization;

namespace Regard.Core;

/// <summary>
/// Input that violates a business rule (missing subject, end before start, unknown status, ...).
/// <see cref="Exception.Message"/> is a sentence in the current language (see <see cref="Loc"/>) that GUI and CLI show unchanged;
/// <see cref="Key"/> is a stable identifier (for example <c>Activity.Error.Subject</c>, also the key of the text) for tests and callers
/// that want to react to one rule.
/// </summary>
public sealed class RegardValidationException : Exception
{
    public RegardValidationException(string key, string message, bool notFound = false) : base(message)
    {
        Key = key;
        NotFound = notFound;
    }

    public string Key { get; }

    /// <summary>True when the input refers to something that does not exist (a linked contact), not to a malformed value.</summary>
    public bool NotFound { get; }

    /// <summary>The error whose message is the text <paramref name="key"/> of the current language, formatted with <paramref name="args"/>.</summary>
    public static RegardValidationException Of(string key, params object?[] args) => new(key, Loc.Format(key, args));

    /// <summary>Like <see cref="Of"/> for a reference to something that does not exist.</summary>
    public static RegardValidationException Missing(string key, params object?[] args) => new(key, Loc.Format(key, args), notFound: true);
}
