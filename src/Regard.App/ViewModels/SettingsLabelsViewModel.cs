using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Services;
using Regard.Localization;

namespace Regard.App.ViewModels;

/// <summary>One label of the settings list: the name is editable, the key is fixed, and the buttons follow the Core rules (default and used labels cannot go away).</summary>
public sealed partial class LabelEditRow : ObservableObject
{
    private readonly string _savedName;
    private readonly string _storedLabel;   // what the database holds; the box shows the translated name of a built-in label

    public LabelEditRow(LabelUsage usage, int index, int count)
    {
        var l = usage.Label;
        Category = l.Category;
        Key = l.Key;
        IsBuiltin = l.IsBuiltin;
        IsDefault = l.IsDefault;
        Hidden = l.Hidden;
        UseCount = usage.UseCount;
        CanDelete = usage.CanDelete;
        CanMoveUp = index > 0;
        CanMoveDown = index < count - 1;
        _name = _savedName = l.DisplayLabel;
        _storedLabel = l.Label;
    }

    public string Category { get; }
    public string Key { get; }
    public bool IsBuiltin { get; }
    public bool IsDefault { get; }
    public bool Hidden { get; }
    public int UseCount { get; }
    public bool CanDelete { get; }
    public bool CanMoveUp { get; }
    public bool CanMoveDown { get; }

    /// <summary>The default cannot be hidden (it is what new rows start with); every other label can.</summary>
    public bool CanHide => Hidden || !IsDefault;

    [ObservableProperty] private string _name;

    public bool IsDirty => !string.Equals(Name, _savedName, StringComparison.Ordinal);

    partial void OnNameChanged(string value) => OnPropertyChanged(nameof(IsDirty));

    /// <summary>"used 3×" / "not used"; a hidden label says so first ("hidden, used 3×").</summary>
    public string UsageText => (Hidden ? L10n.Get("Labels.Hidden") + ", " : "") + (UseCount == 0 ? L10n.Get("Labels.Unused") : L10n.Format("Labels.Used", UseCount));
    public string HideText => Hidden ? L10n.Get("Labels.Show") : L10n.Get("Labels.Hide");
    public string HiddenText => Hidden ? L10n.Get("Labels.HiddenTip") : "";
    /// <summary>A hidden label stays in the list, greyed out, with "Show" to offer it again.</summary>
    public double RowOpacity => Hidden ? 0.55 : 1.0;
    /// <summary>Says what the button does, or why it is disabled (the default cannot be hidden).</summary>
    public string HideTip => Hidden ? L10n.Get("Labels.ShowTip") : CanHide ? L10n.Get("Labels.HideTip") : L10n.Get("Labels.HideDefault");
    public string DeleteTip => CanDelete ? L10n.Get("Labels.DeleteTip") : IsBuiltin ? L10n.Get("Labels.DeleteBuiltin") : IsDefault ? L10n.Get("Labels.DeleteDefault") : L10n.Get("Labels.DeleteBlocked");

    /// <summary>The name to store: an untouched name keeps the stored text (a built-in label stays translatable), a typed one is stored as typed.</summary>
    internal string NameToStore => IsDirty ? Name.Trim() : _storedLabel;
}

/// <summary>The labels of one list (phone, email, address) with the box for a new label.</summary>
public sealed partial class LabelGroup : ObservableObject
{
    public LabelGroup(string category, IEnumerable<LabelEditRow> rows)
    {
        Category = category;
        Title = Loc.Get("Label.Category." + category);
        foreach (var r in rows) Rows.Add(r);
    }

    public string Category { get; }
    public string Title { get; }
    public ObservableCollection<LabelEditRow> Rows { get; } = new();

    [ObservableProperty] private string _newName = "";

    /// <summary>"Add" is enabled once a name is typed.</summary>
    public bool HasNewName => !string.IsNullOrWhiteSpace(NewName);

    partial void OnNewNameChanged(string value) => OnPropertyChanged(nameof(HasNewName));
}

/// <summary>
/// "Labels" on the settings page: the labels of phone numbers, email addresses and addresses with the default per list, reorder, hide, rename and
/// your own labels. All rules (unique names, the default stays visible, only unused labels of your own are deleted) are checked by
/// <see cref="LabelService"/>; this class shows its messages.
/// </summary>
public sealed partial class SettingsLabelsViewModel : ObservableObject
{
    private readonly LabelService _labels;

    public SettingsLabelsViewModel(LabelService labels) => _labels = labels;

    public ObservableCollection<LabelGroup> Groups { get; } = new();

    [ObservableProperty] private string? _message;
    [ObservableProperty] private bool _messageIsError;

    public bool HasMessage => Message is not null;
    partial void OnMessageChanged(string? value) => OnPropertyChanged(nameof(HasMessage));

    public async Task LoadAsync()
    {
        var all = await _labels.ListWithUsageAsync();
        // keep what was typed into the "new label" boxes while the lists are rebuilt
        var typed = Groups.ToDictionary(g => g.Category, g => g.NewName);
        Groups.Clear();
        foreach (var category in LabelCategories.All)
        {
            var list = all.Where(u => u.Label.Category == category).ToList();
            var group = new LabelGroup(category, list.Select((u, i) => new LabelEditRow(u, i, list.Count)));
            if (typed.TryGetValue(category, out var text)) group.NewName = text;
            Groups.Add(group);
        }
    }

    public Task<bool> AddAsync(LabelGroup group) => RunAsync(async () =>
    {
        var name = group.NewName.Trim();
        await _labels.AddAsync(group.Category, name);
        group.NewName = "";
        return L10n.Format("Labels.Added", name);
    });

    /// <summary>Stores the name typed into a row (nothing happens when it was not changed).</summary>
    public Task<bool> SaveNameAsync(LabelEditRow row) => RunAsync(async () =>
    {
        if (!row.IsDirty) return null;
        var renamed = await _labels.RenameAsync(row.Category, row.Key, row.NameToStore);
        return L10n.Format("Labels.Renamed", renamed.DisplayLabel);
    });

    public Task<bool> MoveAsync(LabelEditRow row, int delta) => RunAsync(async () =>
    {
        var group = Groups.First(g => g.Category == row.Category);
        var position = group.Rows.ToList().FindIndex(r => r.Key == row.Key) + 1 + delta;
        await _labels.MoveAsync(row.Category, row.Key, position);
        return null;
    });

    public Task<bool> SetHiddenAsync(LabelEditRow row, bool hidden) => RunAsync(async () =>
    {
        await _labels.SetHiddenAsync(row.Category, row.Key, hidden);
        return L10n.Format(hidden ? "Labels.WasHidden" : "Labels.WasShown", row.Name);
    });

    public Task<bool> SetDefaultAsync(LabelEditRow row) => RunAsync(async () =>
    {
        await _labels.SetDefaultAsync(row.Category, row.Key);
        return L10n.Format("Labels.DefaultSet", row.Name, Loc.Get("Label.Category." + row.Category));
    });

    public Task<bool> DeleteAsync(LabelEditRow row) => RunAsync(async () =>
    {
        await _labels.DeleteAsync(row.Category, row.Key);
        return L10n.Format("Labels.Deleted", row.Name);
    });

    /// <summary>Runs a change, reloads the lists and shows the confirmation (or the Core message). The action returns null for "no message".</summary>
    private async Task<bool> RunAsync(Func<Task<string?>> action)
    {
        try
        {
            var text = await action();
            await LoadAsync();
            Message = text;
            MessageIsError = false;
            return true;
        }
        catch (RegardValidationException ex)
        {
            await LoadAsync();   // a box that held a rejected name shows the stored name again
            Message = Regard.Core.UserMessages.Describe(ex);
            MessageIsError = true;
            return false;
        }
    }
}
