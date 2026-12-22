using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Regard.App.ViewModels;

namespace Regard.App.Views;

/// <summary>Notizen tab of the contact detail (V2). Set <see cref="ContactId"/> to show the notes of a contact.</summary>
public sealed partial class ContactNotesTab : UserControl
{
    public NotesViewModel ViewModel { get; } = App.GetService<NotesViewModel>();

    public ContactNotesTab()
    {
        InitializeComponent();
    }

    public static readonly DependencyProperty ContactIdProperty =
        DependencyProperty.Register(nameof(ContactId), typeof(long), typeof(ContactNotesTab),
            new PropertyMetadata(0L, (d, e) => ((ContactNotesTab)d).OnContactChanged((long)e.NewValue)));

    /// <summary>The contact whose notes are shown (0 = none).</summary>
    public long ContactId
    {
        get => (long)GetValue(ContactIdProperty);
        set => SetValue(ContactIdProperty, value);
    }

    private async void OnContactChanged(long id) => await ViewModel.LoadAsync(id == 0 ? null : id);

    /// <summary>Puts the cursor into the field for a new note (quick action "Notiz").</summary>
    public void FocusNewNote() => NewNote.Focus(FocusState.Programmatic);

    private async void Add_Click(object sender, RoutedEventArgs e) => await ViewModel.AddAsync();

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: NoteItem item }) ViewModel.StartEdit(item);
    }

    private void CancelEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: NoteItem item }) ViewModel.CancelEdit(item);
    }

    private async void SaveEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: NoteItem item }) await ViewModel.SaveEditAsync(item);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: NoteItem item }) await ViewModel.DeleteAsync(item);
    }
}
