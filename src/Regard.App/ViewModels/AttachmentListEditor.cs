using System.Collections.ObjectModel;
using Regard.App.Helpers;
using Regard.Core.Models;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>One file in an attachment list: either already stored (Existing) or picked but not saved yet (SourcePath).</summary>
public sealed class AttachmentChip
{
    public AttachmentChip(Attachment existing)
    {
        Existing = existing;
        Name = existing.FileName;
        Size = existing.Size;
    }

    public AttachmentChip(string sourcePath, long size)
    {
        SourcePath = sourcePath;
        Name = Path.GetFileName(sourcePath);
        Size = size;
    }

    public Attachment? Existing { get; }
    public string? SourcePath { get; }
    public string Name { get; }
    public long Size { get; }
    public bool IsPending => Existing == null;
    public string SizeText => ActivityText.Size(Size);
    public string ToolTip => IsPending ? Name + " (" + L10n.Get("Attach.NotSavedYet") + ")" : Name;
}

/// <summary>
/// Attachment list of an editor dialog. Adding and removing only changes the list; the files are copied
/// (and removed rows deleted) when the owner is saved (<see cref="ApplyAsync"/>), so "Abbrechen" leaves everything as it was.
/// </summary>
public sealed class AttachmentListEditor
{
    private readonly List<long> _removed = new();

    public ObservableCollection<AttachmentChip> Items { get; } = new();

    public void LoadExisting(IEnumerable<Attachment> attachments)
    {
        Items.Clear();
        _removed.Clear();
        foreach (var a in attachments) Items.Add(new AttachmentChip(a));
    }

    /// <summary>Adds a file from disk; false when it does not exist (for example a dropped folder) or is already in the list.</summary>
    public bool AddFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        var full = Path.GetFullPath(path);
        if (Items.Any(i => i.IsPending && string.Equals(i.SourcePath, full, StringComparison.OrdinalIgnoreCase))) return false;
        Items.Add(new AttachmentChip(full, new FileInfo(full).Length));
        return true;
    }

    public int AddFiles(IEnumerable<string> paths) => paths.Count(AddFile);

    public void Remove(AttachmentChip chip)
    {
        if (!Items.Remove(chip)) return;
        if (chip.Existing != null) _removed.Add(chip.Existing.Id);
    }

    public bool HasChanges => _removed.Count > 0 || Items.Any(i => i.IsPending);

    /// <summary>Deletes removed attachments and copies the added files to the owner. Returns the number of added files.</summary>
    public async Task<int> ApplyAsync(AttachmentService service, string ownerType, long ownerId, CancellationToken ct = default)
    {
        foreach (var id in _removed) await service.DeleteAsync(id, ct);
        _removed.Clear();
        var added = 0;
        foreach (var chip in Items.Where(i => i.IsPending).ToList())
        {
            await service.AddAsync(ownerType, ownerId, chip.SourcePath!, ct);
            added++;
        }
        return added;
    }
}
