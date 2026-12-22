using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core.Quality;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>One value of a merge field: what contact <see cref="ContactId"/> has there, and whether it is the one that wins.</summary>
public sealed partial class MergeCell : ObservableObject
{
    public MergeCell(long contactId, string? value, bool isSelected)
    {
        ContactId = contactId;
        Value = value ?? "";
        _isSelected = isSelected;
    }

    public long ContactId { get; }
    public string Value { get; }
    public bool IsEmpty => string.IsNullOrWhiteSpace(Value);
    public string Text => IsEmpty ? ContactFormat.Empty : Value;
    [ObservableProperty] private bool _isSelected;
}

/// <summary>One row of the comparison: a field with the value of each contact side by side. Only rows with at least two different values are a choice.</summary>
public sealed class MergeFieldRow
{
    public MergeFieldRow(string name, string label, IReadOnlyList<MergeCell> cells)
    {
        Name = name;
        Label = label;
        Cells = cells;
        var distinct = cells.Where(c => !c.IsEmpty).Select(c => c.Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        IsChoice = distinct >= 2;
        HasValue = distinct >= 1;
    }

    public string Name { get; }
    public string Label { get; }
    public IReadOnlyList<MergeCell> Cells { get; }
    public bool IsChoice { get; }
    public bool HasValue { get; }
}

/// <summary>
/// The merge dialog: which contact to keep, and per field whose value wins (radio buttons side by side). Preview and merge go through
/// <see cref="ContactMergeService"/>; this class only builds the <see cref="MergePlan"/> from the choices.
/// </summary>
public sealed partial class MergeViewModel : ObservableObject
{
    private readonly ContactMergeService _service;
    private readonly Dictionary<string, long> _choices = new(StringComparer.OrdinalIgnoreCase);

    public MergeViewModel(ContactMergeService service) => _service = service;

    public IReadOnlyList<ContactLabel> Contacts { get; private set; } = [];
    public ObservableCollection<MergeFieldRow> Fields { get; } = new();

    [ObservableProperty] private long _keepId;
    [ObservableProperty] private string? _error;

    public bool HasError => Error is not null;
    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));

    /// <summary>Explicit choices the user made (field name → contact id); fields without a choice follow the Core rule.</summary>
    public IReadOnlyDictionary<string, long> Choices => _choices;

    public IReadOnlyList<long> MergeIds => Contacts.Select(c => c.Id).Where(id => id != KeepId).ToList();

    public MergePlan BuildPlan() => new(KeepId, MergeIds, new Dictionary<string, long>(_choices, StringComparer.OrdinalIgnoreCase));

    /// <summary>Starts with the first contact as the one to keep and loads the field comparison.</summary>
    public async Task InitializeAsync(IReadOnlyList<ContactLabel> contacts)
    {
        Contacts = contacts;
        _choices.Clear();
        KeepId = contacts.Count > 0 ? contacts[0].Id : 0;
        await ReloadPreviewAsync();
    }

    /// <summary>Another contact is kept: its values are the default again, earlier choices are dropped.</summary>
    public async Task SetKeepAsync(long id)
    {
        if (id == KeepId || Contacts.All(c => c.Id != id)) return;
        KeepId = id;
        _choices.Clear();
        await ReloadPreviewAsync();
    }

    /// <summary>The user picked the value of <paramref name="contactId"/> for a field.</summary>
    public void Choose(string field, long contactId)
    {
        _choices[field] = contactId;
        var row = Fields.FirstOrDefault(f => f.Name == field);
        if (row is null) return;
        foreach (var cell in row.Cells) cell.IsSelected = cell.ContactId == contactId;
    }

    public async Task ReloadPreviewAsync()
    {
        try
        {
            var preview = await _service.PreviewAsync(BuildPlan());
            Fields.Clear();
            foreach (var f in preview.Fields)
            {
                var cells = Contacts.Select(c => new MergeCell(c.Id, f.Values.TryGetValue(c.Id, out var v) ? v : null, c.Id == f.SelectedSource)).ToList();
                var row = new MergeFieldRow(f.Name, f.Label, cells);
                if (row.HasValue) Fields.Add(row);   // fields that are empty everywhere are not shown
            }
            Error = null;
        }
        catch (Exception ex)
        {
            Error = Regard.Core.UserMessages.Describe(ex);
        }
    }

    /// <summary>Merges. True on success; on failure <see cref="Error"/> has the message and nothing was changed (Core runs one transaction).</summary>
    public async Task<bool> MergeAsync()
    {
        try
        {
            await _service.MergeAsync(BuildPlan());
            ActivityChanges.Raise();   // lists, history and "zuletzt erreicht" reload
            return true;
        }
        catch (Exception ex)
        {
            Error = Regard.Core.UserMessages.Describe(ex);
            return false;
        }
    }
}
