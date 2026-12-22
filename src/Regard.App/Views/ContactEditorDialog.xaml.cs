using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Regard.App.Helpers;
using Regard.App.ViewModels;

namespace Regard.App.Views;

/// <summary>Editor for a new or an existing contact (K1, K2). Ctrl+S saves. <see cref="SavedContactId"/> is set when the contact was saved.</summary>
public sealed partial class ContactEditorDialog : ContentDialog
{
    public ContactEditorViewModel ViewModel { get; }

    /// <summary>The id of the saved contact; null when the dialog was cancelled.</summary>
    public long? SavedContactId { get; private set; }

    public ContactEditorDialog(ContactEditorViewModel viewModel, XamlRoot xamlRoot)
    {
        ViewModel = viewModel;
        XamlRoot = xamlRoot;
        InitializeComponent();
        Title = ViewModel.WindowTitle;
        // The form scrolls; the dialog uses most of the window height.
        FormScroll.MaxHeight = Math.Max(320, xamlRoot.Size.Height - 230);
        foreach (var tag in ViewModel.KnownTags.Take(40))
        {
            var item = new MenuFlyoutItem { Text = tag };
            item.Click += (_, _) => ViewModel.AddTag(tag);
            KnownTagsMenu.Items.Add(item);
        }
        KnownTagsButton.Visibility = Ui.Show(ViewModel.KnownTags.Count > 0);
        ViewModel.NewStatusRequested += (_, _) => ShowNewStatusFlyout();
        ViewModel.NewLabelRequested += (_, request) => ShowNewLabelFlyout(request);
        // A person starts in the first name, a company in the company field.
        Opened += (_, _) => (ViewModel.InitialFocus == EditorFocus.Company ? CompanyBox : (Control)FirstNameBox).Focus(FocusState.Programmatic);
        // --dialog new-contact-save (screenshots): press Save on the empty form to show the message.
        if (App.StartArgs.Dialog == "new-contact-save") Opened += async (_, _) => { await Task.Delay(300); await ViewModel.SaveAsync(); };
    }

    /// <summary>The salutation box is editable: typed text is taken over when Enter is pressed or the box loses focus.</summary>
    private void Salutation_TextSubmitted(ComboBox sender, ComboBoxTextSubmittedEventArgs args)
    {
        ViewModel.Salutation = args.Text;
        args.Handled = true;
    }

    private void Salutation_LostFocus(object sender, RoutedEventArgs e) => ViewModel.Salutation = SalutationCombo.Text;

    /// <summary>
    /// "Neuer Status …": a small form (name, short code, color) next to the status combo. The short code is suggested from the name until it is
    /// edited. Creating goes through StatusService (via the view model) and selects the new status for this contact.
    /// </summary>
    private void ShowNewStatusFlyout()
    {
        var labelBox = new TextBox { Header = L10n.Get("NewStatus_Label.Header") };
        var codeBox = new TextBox { Header = L10n.Get("NewStatus_Code.Header"), MaxLength = 8 };
        var color = new StatusColorButton { Hex = StatusColors.Presets[ViewModel.Statuses.Count % StatusColors.Presets.Length] };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"] };
        var create = new Button { Content = L10n.Get("NewStatus_Create.Content"), Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var cancel = new Button { Content = L10n.Get("NewStatus_Cancel.Content") };
        var flyout = new Flyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };

        var codeEdited = false;
        var auto = false;
        labelBox.TextChanged += (_, _) =>
        {
            if (codeEdited) return;
            auto = true;
            codeBox.Text = ViewModel.SuggestStatusCode(labelBox.Text);
            auto = false;
        };
        codeBox.TextChanged += (_, _) => { if (!auto) codeEdited = true; };

        async Task CreateAsync()
        {
            var message = await ViewModel.CreateStatusAsync(codeBox.Text, labelBox.Text, color.Hex);
            if (message is null) { flyout.Hide(); return; }
            error.Text = message;
            error.Visibility = Visibility.Visible;
        }
        create.Click += async (_, _) => await CreateAsync();
        cancel.Click += (_, _) => flyout.Hide();
        void EnterCreates(object s, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; _ = CreateAsync(); }
        }
        labelBox.KeyDown += EnterCreates;
        codeBox.KeyDown += EnterCreates;

        var colorRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        colorRow.Children.Add(new TextBlock { Text = L10n.Get("NewStatus_Color.Text"), VerticalAlignment = VerticalAlignment.Center });
        colorRow.Children.Add(color);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(create);
        var panel = new StackPanel { Spacing = 10, Width = 300 };
        panel.Children.Add(new TextBlock { Text = L10n.Get("NewStatus_Title.Text"), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        panel.Children.Add(labelBox);
        panel.Children.Add(codeBox);
        panel.Children.Add(colorRow);
        panel.Children.Add(error);
        panel.Children.Add(buttons);
        flyout.Content = panel;
        flyout.Opened += (_, _) => labelBox.Focus(FocusState.Programmatic);
        flyout.ShowAt(StatusCombo);
    }

    /// <summary>
    /// "Neues Label …" in a label combo: a small form (the name) next to that combo. Creating goes through LabelService (via the view model),
    /// offers the label in every row of the list and selects it in this row. A name that exists already just selects that label.
    /// </summary>
    private void ShowNewLabelFlyout(NewLabelRequest request)
    {
        var nameBox = new TextBox { Header = L10n.Get("NewLabel_Name.Header"), MaxLength = Regard.Core.Services.LabelService.MaxLabelLength };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"] };
        var create = new Button { Content = L10n.Get("NewLabel_Create.Content"), Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var cancel = new Button { Content = L10n.Get("NewLabel_Cancel.Content") };
        var flyout = new Flyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };

        async Task CreateAsync()
        {
            var message = await ViewModel.CreateLabelAsync(request.Category, nameBox.Text, request.Row);
            if (message is null) { flyout.Hide(); return; }
            error.Text = message;
            error.Visibility = Visibility.Visible;
        }
        create.Click += async (_, _) => await CreateAsync();
        cancel.Click += (_, _) => flyout.Hide();
        nameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; _ = CreateAsync(); }
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(create);
        var panel = new StackPanel { Spacing = 10, Width = 280 };
        panel.Children.Add(new TextBlock { Text = L10n.Get("NewLabel_Title.Text"), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        panel.Children.Add(nameBox);
        panel.Children.Add(error);
        panel.Children.Add(buttons);
        flyout.Content = panel;
        flyout.Opened += (_, _) => nameBox.Focus(FocusState.Programmatic);
        flyout.ShowAt(FindLabelCombo(FormScroll, request.Row) ?? FormScroll);
    }

    /// <summary>The combo box of a row (its Tag is the row), searched in the visual tree.</summary>
    private static FrameworkElement? FindLabelCombo(DependencyObject root, LabeledEdit row)
    {
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is ComboBox { Tag: LabeledEdit tagged } combo && ReferenceEquals(tagged, row)) return combo;
            if (FindLabelCombo(child, row) is { } found) return found;
        }
        return null;
    }

    private async void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            SavedContactId = await ViewModel.SaveAsync();
            if (SavedContactId is null) args.Cancel = true;   // invalid or failed: stay open, the message is shown at the top
        }
        finally { deferral.Complete(); }
    }

    private async void Save_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SavedContactId = await ViewModel.SaveAsync();
        if (SavedContactId is not null) Hide();
    }

    private void AddPhone_Click(object sender, RoutedEventArgs e) => ViewModel.AddPhone();
    private void AddEmail_Click(object sender, RoutedEventArgs e) => ViewModel.AddEmail();
    private void AddAddress_Click(object sender, RoutedEventArgs e) => ViewModel.AddAddress();
    private void AddPerson_Click(object sender, RoutedEventArgs e) => ViewModel.AddPerson();
    private void AddTag_Click(object sender, RoutedEventArgs e) => ViewModel.AddTag();

    private void RemovePhone_Click(object sender, RoutedEventArgs e) { if (Row<PhoneEdit>(sender) is { } r) ViewModel.Phones.Remove(r); }
    private void RemoveEmail_Click(object sender, RoutedEventArgs e) { if (Row<EmailEdit>(sender) is { } r) ViewModel.Emails.Remove(r); }
    private void RemoveAddress_Click(object sender, RoutedEventArgs e) { if (Row<AddressEdit>(sender) is { } r) ViewModel.Addresses.Remove(r); }
    private void RemovePerson_Click(object sender, RoutedEventArgs e) { if (Row<PersonEdit>(sender) is { } r) ViewModel.Persons.Remove(r); }
    private void RemoveTag_Click(object sender, RoutedEventArgs e) { if (Row<TagEdit>(sender) is { } r) ViewModel.Tags.Remove(r); }

    private static T? Row<T>(object sender) where T : class => (sender as FrameworkElement)?.Tag as T;
}
