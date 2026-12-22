using System.Globalization;
using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Search;
using Regard.Localization;

namespace Regard.Cli;

/// <summary>What one command run sees: arguments, global options, output and the Core services.</summary>
public sealed class CliContext
{
    private readonly Dictionary<long, string> _names = new();

    public CliContext(CliCommand command, ParsedArgs args, GlobalOptions globals, TextWriter output, TextWriter error,
        CliEnvironment env, CliServices? services)
    {
        Command = command; Args = args; Globals = globals; Out = output; Err = error; Env = env; _services = services;
    }

    private readonly CliServices? _services;
    public CliCommand Command { get; }
    public ParsedArgs Args { get; }
    public GlobalOptions Globals { get; }
    public TextWriter Out { get; }
    public TextWriter Err { get; }
    public CliEnvironment Env { get; }
    public TimeProvider Time => Env.Time;
    public bool Json => Globals.Json;
    /// <summary>The data folder of this run (for commands that do not open the database, such as the language setting).</summary>
    public DataLocation DataFolder => DataLocation.Resolve(Globals.Demo, Env.GetEnv, null, Globals.DataDir);
    public CliServices Svc => _services ?? throw new InvalidOperationException("The command does not open the database.");

    // ---- arguments ----

    public bool Has(string option) => Args.Options.ContainsKey(option);
    public bool Flag(string name) => Args.Flags.Contains(name);
    public string? Opt(string name) => Args.Options.TryGetValue(name, out var l) ? l[^1] : null;
    public IReadOnlyList<string> OptAll(string name) => Args.Options.TryGetValue(name, out var l) ? l : [];

    /// <summary>All values of a repeatable option, each split at commas.</summary>
    public List<string> OptCsv(string name) =>
        OptAll(name).SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();

    public string Require(string option) =>
        Opt(option) is { Length: > 0 } v ? v : throw new UsageException(Loc.Format("Cli.CliContext.IsMissingHelpRegardHelp", option, Command.Name));

    public string Positional(int index, string what) =>
        index < Args.Positionals.Count ? Args.Positionals[index] : throw new UsageException(Loc.Format("Cli.CliContext.IsMissingUsageRegard", what, Command.Usage));

    public long Id(int index, string what) => ParseId(Positional(index, what), what);

    public static long ParseId(string text, string what) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? id : throw new UsageException(Loc.Format("Cli.CliContext.MustBeANumberWas", what, text));

    public long? OptId(string option, string what) => Opt(option) is { } v ? ParseId(v, "--" + option) : null;

    public void NoExtraPositionals(int expected)
    {
        if (Args.Positionals.Count > expected)
            throw new UsageException(Loc.Format("Cli.CliContext.UnexpectedArgumentUsageRegard", Args.Positionals[expected], Command.Usage));
    }

    // ---- values ----

    /// <summary>Case-insensitive match against a fixed list of keys (priority, kinds, types); the words of the string tables are accepted too.</summary>
    public static string Canon(string value, IEnumerable<string> allowed, string option)
    {
        var list = allowed.ToList();
        var hit = list.FirstOrDefault(a => string.Equals(a, value, StringComparison.OrdinalIgnoreCase));
        // the word in either language ("Anruf", "call") also names the key
        hit ??= ReferenceEquals(allowed, ActivityTypes.All) ? Labels.ParseActivityType(value)
            : ReferenceEquals(allowed, HistoryTypes.All) ? Labels.ParseHistoryType(value)
            : ReferenceEquals(allowed, Priorities.All) ? Labels.ParsePriority(value) : null;
        return hit ?? throw new UsageException(Loc.Format("Cli.CliContext.IsNotValidAllowed", option, value, string.Join(", ", list)));
    }

    /// <summary>
    /// The key of the label a phone, email or address option names (<paramref name="options"/> are the option names that may carry it, for
    /// example <c>phone-label</c> and the older <c>phone-kind</c>); without a value the default label of the category. An unknown label is a usage error
    /// that lists the labels there are.
    /// </summary>
    public async Task<string> LabelKeyAsync(string category, params string[] options)
    {
        var option = options.FirstOrDefault(Has);
        if (option == null || string.IsNullOrWhiteSpace(Opt(option))) return await Svc.Labels.DefaultKeyAsync(category);
        var value = Opt(option)!;
        if (await Svc.Labels.ResolveAsync(category, value) is { } key) return key;
        var allowed = (await Svc.Labels.ListAsync(category)).Select(l => l.DisplayLabel);
        throw new UsageException(Loc.Format("Cli.CliContext.IsNotValidAllowed", option, value, string.Join(", ", allowed)));
    }

    /// <summary>The text of a stored label key in the current language (the key itself for an unknown one).</summary>
    public async Task<string> LabelNameAsync(string category, string key) => (await Svc.Labels.LoadCatalogAsync()).Display(category, key);

    /// <summary>Accepts the formats of <see cref="DateInput"/> (31.01.2026, 31.01.26, 2026-01-31, with optional HH:mm; heute, morgen, jetzt).</summary>
    public DateTimeOffset ParseDate(string text, string option, out bool hasTime) =>
        DateInput.TryParse(text, Time, out var value, out hasTime)
            ? value
            : throw new UsageException(Loc.Format("Cli.CliContext.IsNotADateAllowed", option, text, DateInput.Formats));

    // ---- lookups ----

    public async Task<Contact> RequireContactAsync(long id) =>
        await Svc.Contacts.GetAsync(id) ?? throw new CliFailure(Loc.Format("Cli.CliContext.ContactNotFound", id));

    /// <summary>Display name of a contact (cached per run); "#id" if it does not exist.</summary>
    public async Task<string> ContactNameAsync(long id)
    {
        if (_names.TryGetValue(id, out var n)) return n;
        var c = await Svc.Contacts.GetAsync(id);
        return _names[id] = c == null ? "#" + id : ContactSearch.DisplayName(c);
    }

    public async Task<string> ContactNamesAsync(IEnumerable<long> ids) =>
        string.Join("; ", await Task.WhenAll(ids.Select(ContactNameAsync)));

    // ---- output ----

    public void Line(string text = "") => Out.WriteLine(text);

    public void WriteJson(object? value) => Out.WriteLine(CliOutput.ToJson(value));

    /// <summary>Prints the JSON value with --json, otherwise runs the human renderer.</summary>
    public int Emit(object? json, Action human)
    {
        if (Json) WriteJson(json); else human();
        return 0;
    }

    /// <summary>Destructive commands need --yes; a console host may ask instead. Returns false when the user said no.</summary>
    public async Task<bool> ConfirmAsync(string question)
    {
        if (Globals.Yes) return true;
        if (Env.PromptInput == null)
            throw new ConfirmationRequiredException(Loc.Format("Cli.CliContext.ToConfirmAddYesUsage", question, Command.Usage));
        await Err.WriteAsync(Loc.Format("Cli.CliContext.ContinueYN", question));
        await Err.FlushAsync();
        var answer = (await Env.PromptInput.ReadLineAsync())?.Trim();
        return answer is not null && CliAliases.Words("Cli.YesAnswers").Contains(answer.ToLowerInvariant());
    }
}
