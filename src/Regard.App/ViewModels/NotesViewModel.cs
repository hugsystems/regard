using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core.Models;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>One note in the Notizen tab; <see cref="EditText"/> is the text while the note is being edited.</summary>
public sealed partial class NoteItem : ObservableObject
{
    public NoteItem(Note note) { Note = note; _text = note.Text; _editText = note.Text; }
    public Note Note { get; }
    public long Id => Note.Id;
    public string DateText => ContactFormat.DateTime(Note.CreatedAt) + (Note.UpdatedAt > Note.CreatedAt.AddSeconds(1) ? " · " + L10n.Get("Notes.Edited") : "");
    [ObservableProperty] private string _text;
    [ObservableProperty] private string _editText;
    [ObservableProperty] private bool _isEditing;
    public bool IsReading => !IsEditing;
    partial void OnIsEditingChanged(bool value) => OnPropertyChanged(nameof(IsReading));
}

/// <summary>Notes of one contact (V2): list newest first, add, edit, delete. Only calls <see cref="NoteService"/>.</summary>
public sealed partial class NotesViewModel : ObservableObject
{
    private readonly NoteService _notes;
    private long? _contactId;
    private int _request;

    public NotesViewModel(NoteService notes) { _notes = notes; }

    public ObservableCollection<NoteItem> Items { get; } = new();
    [ObservableProperty] private string _newText = "";
    [ObservableProperty] private string? _error;

    public bool HasError => Error is not null;
    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));

    public bool IsEmpty => Items.Count == 0;
    public bool CanAdd => _contactId != null && !string.IsNullOrWhiteSpace(NewText);
    partial void OnNewTextChanged(string value) => OnPropertyChanged(nameof(CanAdd));

    public async Task LoadAsync(long? contactId)
    {
        var request = ++_request;
        _contactId = contactId;
        NewText = "";
        Error = null;
        if (contactId is not { } id) { Items.Clear(); OnPropertyChanged(nameof(IsEmpty)); OnPropertyChanged(nameof(CanAdd)); return; }
        var notes = await _notes.GetForContactAsync(id);
        if (request != _request) return;
        Items.Clear();
        foreach (var n in notes) Items.Add(new NoteItem(n));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CanAdd));
    }

    public async Task AddAsync()
    {
        if (!CanAdd) return;
        try
        {
            await _notes.AddAsync(_contactId!.Value, NewText.Trim());
            await LoadAsync(_contactId);
        }
        catch (Exception ex) { Error = Regard.Core.UserMessages.Describe(ex); }
    }

    public void StartEdit(NoteItem item)
    {
        item.EditText = item.Text;
        item.IsEditing = true;
    }

    public void CancelEdit(NoteItem item) => item.IsEditing = false;

    public async Task SaveEditAsync(NoteItem item)
    {
        var text = item.EditText.Trim();
        if (text.Length == 0) return;   // an empty note is deleted explicitly, not by accident
        try
        {
            await _notes.UpdateAsync(item.Id, text);
            await LoadAsync(_contactId);
        }
        catch (Exception ex) { Error = Regard.Core.UserMessages.Describe(ex); }
    }

    public async Task DeleteAsync(NoteItem item)
    {
        try
        {
            await _notes.DeleteAsync(item.Id);
            await LoadAsync(_contactId);
        }
        catch (Exception ex) { Error = Regard.Core.UserMessages.Describe(ex); }
    }
}
