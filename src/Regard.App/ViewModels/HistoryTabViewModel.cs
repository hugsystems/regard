using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>One entry of the type filter of the history tab (<see cref="Type"/> null = all types).</summary>
public sealed record HistoryFilter(string? Type, string Label);

/// <summary>Display model of a history entry with its attachments.</summary>
public sealed class HistoryRow
{
    public HistoryRow(HistoryEntry entry, IReadOnlyList<AttachmentChip> attachments)
    {
        Entry = entry;
        Attachments = attachments;
    }

    public HistoryEntry Entry { get; }
    public IReadOnlyList<AttachmentChip> Attachments { get; }

    public long Id => Entry.Id;
    public string Type => Entry.Type;
    public string Subject => Entry.Subject;
    public string Details => Entry.Details ?? "";
    public string Glyph => ActivityText.HistoryGlyph(Entry.Type);
    public string DateText => ActivityText.DateTime(Entry.OccurredAt.DateTime);
    public string MetaText => Labels.HistoryType(Entry.Type) + " · " + DateText;
    public bool HasDetails => Details.Length > 0;
    public bool HasAttachments => Attachments.Count > 0;
}

/// <summary>History of one contact, newest first, with a type filter; add/edit/delete go through Core.</summary>
public sealed partial class HistoryTabViewModel : ObservableObject
{
    private readonly HistoryService _history;
    private readonly AttachmentService _attachments;
    private int _version;

    public HistoryTabViewModel(HistoryService history, AttachmentService attachments)
    {
        _history = history;
        _attachments = attachments;
        Filters = new[] { new HistoryFilter(null, L10n.Get("History.FilterAll")) }
            .Concat(HistoryTypes.All.Select(t => new HistoryFilter(t, Labels.HistoryType(t)))).ToList();
        _selectedFilter = Filters[0];
    }

    public IReadOnlyList<HistoryFilter> Filters { get; }
    public ObservableCollection<HistoryRow> Entries { get; } = new();
    public long ContactId { get; private set; }

    [ObservableProperty] private HistoryFilter _selectedFilter;
    [ObservableProperty] private bool _isEmpty = true;

    partial void OnSelectedFilterChanged(HistoryFilter value)
    {
        if (ContactId != 0) _ = ReloadAsync();
    }

    public Task LoadAsync(long contactId)
    {
        ContactId = contactId;
        return ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        var version = ++_version;
        var contactId = ContactId;
        var rows = new List<HistoryRow>();
        if (contactId != 0)
        {
            var entries = await _history.GetForContactAsync(contactId, SelectedFilter?.Type);
            foreach (var e in entries)
            {
                var files = await _attachments.ListAsync(OwnerTypes.History, e.Id);
                rows.Add(new HistoryRow(e, files.Select(f => new AttachmentChip(f)).ToList()));
            }
        }
        if (version != _version) return;
        Entries.Clear();
        foreach (var r in rows) Entries.Add(r);
        IsEmpty = rows.Count == 0;
    }

    public async Task DeleteAsync(HistoryRow row)
    {
        await _history.DeleteAsync(row.Id);
        ActivityChanges.Raise();
    }

    public string FullPath(Attachment a) => _attachments.GetFullPath(a);
}
