using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>One file of the "Dateien" tab.</summary>
public sealed class FileRow
{
    public FileRow(ContactFile file, string fullPath)
    {
        File = file;
        FullPath = fullPath;
    }

    public ContactFile File { get; }
    public string FullPath { get; }
    public string Name => File.Attachment.FileName;
    public string SizeText => ActivityText.Size(File.Attachment.Size);

    /// <summary>Where the file belongs: "Verlauf: subject" or "Termin: subject".</summary>
    public string OwnerText => L10n.Get(File.IsFromHistory ? "Files.FromHistory" : "Files.FromActivity") + " " + File.OwnerSubject;

    public string MetaText => ActivityText.Date(File.OwnerDate.DateTime) + " · " + SizeText;
}

/// <summary>All attachments of a contact across history entries and appointments.</summary>
public sealed partial class ContactFilesViewModel : ObservableObject
{
    private readonly ContactFileService _files;
    private readonly AttachmentService _attachments;
    private int _version;

    public ContactFilesViewModel(ContactFileService files, AttachmentService attachments)
    {
        _files = files;
        _attachments = attachments;
    }

    public long ContactId { get; private set; }
    public ObservableCollection<FileRow> Files { get; } = new();
    [ObservableProperty] private bool _isEmpty = true;

    public Task LoadAsync(long contactId)
    {
        ContactId = contactId;
        return ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        var version = ++_version;
        var list = ContactId == 0 ? [] : await _files.ListForContactAsync(ContactId);
        if (version != _version) return;
        Files.Clear();
        foreach (var f in list) Files.Add(new FileRow(f, _attachments.GetFullPath(f.Attachment)));
        IsEmpty = Files.Count == 0;
    }
}
