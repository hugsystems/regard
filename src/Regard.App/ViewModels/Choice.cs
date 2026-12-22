using System.Collections.ObjectModel;
using Regard.Core;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>One entry of a pick list: the stored key and the word shown for it in the current language.</summary>
public sealed record Choice(string Key, string Label)
{
    public override string ToString() => Label;
}

/// <summary>The pick lists of the forms. The stored values are language-neutral keys, the labels come from Core (<see cref="Labels"/>).</summary>
public static class Choices
{
    public static IReadOnlyList<Choice> ActivityTypes() => Of("Activity.Type.", Regard.Core.ActivityTypes.All);
    public static IReadOnlyList<Choice> Priorities() => Of("Priority.", Regard.Core.Priorities.All);
    public static IReadOnlyList<Choice> HistoryTypes() => Of("History.Type.", Regard.Core.HistoryTypes.All);

    /// <summary>The visible labels of a list (phone, email, address) in the order of Settings › Labels, with their texts in the current language.</summary>
    public static ObservableCollection<Choice> Labels(LabelCatalog catalog, string category) =>
        new(catalog.Visible(category).Select(l => new Choice(l.Key, l.DisplayLabel)));

    private static IReadOnlyList<Choice> Of(string prefix, IEnumerable<string> keys) =>
        Regard.Core.Labels.Choices(prefix, keys).Select(c => new Choice(c.Key, c.Label)).ToList();
}
