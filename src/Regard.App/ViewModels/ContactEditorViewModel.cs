using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using Regard.App.Helpers;
using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>
/// A row of the editor that carries a label (phone, email, address). <see cref="Kind"/> is the key of the label; <see cref="KindOptions"/> is the
/// list the editor shows for this kind of row (shared by all rows of the list, so a label created in one row is offered in the others).
/// Choosing the last entry ("New label …") never sticks: the previous label comes back and <see cref="NewLabelRequested"/> asks the dialog for a name.
/// </summary>
public abstract partial class LabeledEdit : ObservableObject
{
    private string _previousKind;

    protected LabeledEdit(string category, string kind, ObservableCollection<Choice>? options)
    {
        Category = category;
        _kind = _previousKind = kind;
        KindOptions = options ?? Choices.Labels(LabelCatalog.BuiltIn(), category);
    }

    public string Category { get; }

    public ObservableCollection<Choice> KindOptions { get; }

    [ObservableProperty] private string _kind;

    /// <summary>Raised when the user picked "New label …".</summary>
    public event EventHandler? NewLabelRequested;

    partial void OnKindChanged(string value)
    {
        if (value == ContactEditorViewModel.NewLabelKey)
        {
            // the pseudo entry is not a value: put the previous label back and ask for the new one
            Kind = _previousKind;
            NewLabelRequested?.Invoke(this, EventArgs.Empty);
        }
        else if (string.IsNullOrEmpty(value))
            Kind = _previousKind;   // a combo box that lost its selection (items replaced) must not leave the row without a label
        else
            _previousKind = value;
    }
}

public sealed partial class PhoneEdit : LabeledEdit
{
    public PhoneEdit() : base(LabelCategories.Phone, PhoneKinds.Business, null) { }
    public PhoneEdit(string kind, ObservableCollection<Choice> options) : base(LabelCategories.Phone, kind, options) { }
    [ObservableProperty] private string _number = "";
}

public sealed partial class EmailEdit : LabeledEdit
{
    public EmailEdit() : base(LabelCategories.Email, EmailKinds.Business, null) { }
    public EmailEdit(string kind, ObservableCollection<Choice> options) : base(LabelCategories.Email, kind, options) { }
    [ObservableProperty] private string _address = "";
}

public sealed partial class AddressEdit : LabeledEdit
{
    public AddressEdit() : base(LabelCategories.Address, AddressKinds.Business, null) { }
    public AddressEdit(string kind, ObservableCollection<Choice> options) : base(LabelCategories.Address, kind, options) { }
    [ObservableProperty] private string _street = "";
    [ObservableProperty] private string _zip = "";
    [ObservableProperty] private string _city = "";
    [ObservableProperty] private string _country = "";
}

public sealed partial class PersonEdit : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _jobTitle = "";
    [ObservableProperty] private string _phone = "";
    [ObservableProperty] private string _email = "";
    [ObservableProperty] private string _note = "";
}

public sealed partial class TagEdit : ObservableObject
{
    public TagEdit(string name = "") { _name = name; }
    [ObservableProperty] private string _name;
}

/// <summary>The field of the contact editor that gets the keyboard focus when the dialog opens.</summary>
public enum EditorFocus { FirstName, Company }

/// <summary>Kind of contact as shown in the editor combo.</summary>
public sealed record ContactKindOption(string Value, string Label);

/// <summary>The dialog is asked for the name of a new label for <see cref="Row"/> (category: phone, email or address).</summary>
public sealed record NewLabelRequest(string Category, LabeledEdit Row);

/// <summary>
/// Editable copy of a <see cref="Contact"/> for the editor dialog (new + edit): flat fields plus add/remove row lists.
/// <see cref="Validate"/> mirrors the Core rule (one filled field is enough); <see cref="SaveAsync"/> calls the Core service.
/// </summary>
public sealed partial class ContactEditorViewModel : ObservableObject
{
    private readonly Contact _source;
    private readonly ContactService _service;

    /// <summary>Code of the first combo entry "No status": saved as no status at all.</summary>
    public const string NoStatusCode = "";

    /// <summary>Code of the last combo entry "New status …" (never saved on a contact).</summary>
    public const string NewStatusCode = "\u0001new";

    /// <summary>Key of the last entry of a label combo, "New label …" (never saved on a contact).</summary>
    public const string NewLabelKey = "\u0001newlabel";

    private readonly StatusService? _statusService;
    private readonly LabelService? _labelService;
    private readonly LabelCatalog _labels;
    private bool _resettingStatus;

    public ContactEditorViewModel(Contact contact, IReadOnlyList<Status> statuses, ContactService service, IEnumerable<string>? knownTags = null,
        StatusService? statusService = null, LabelService? labelService = null, LabelCatalog? labels = null)
    {
        _source = contact;
        _service = service;
        _statusService = statusService;
        _labelService = labelService;
        _labels = labels ?? LabelCatalog.BuiltIn();
        IsNew = contact.Id == 0;
        Statuses = statuses;
        // "No status" first: a contact may have no status, and the combo needs a way back to that after a status was picked.
        StatusOptions.Add(new Status { Code = NoStatusCode, Label = L10n.Get("Editor.NoStatus"), Color = "#808080" });
        foreach (var s in statuses) StatusOptions.Add(s);
        if (statusService is not null) StatusOptions.Add(new Status { Code = NewStatusCode, Label = L10n.Get("Editor.NewStatusItem"), Color = "#808080" });
        KnownTags = knownTags?.ToList() ?? [];

        // the pick lists of the three kinds of rows: the visible labels, plus the labels this contact already has (hidden or unknown ones),
        // plus "New label …" at the end when labels can be created
        PhoneKindOptions = BuildOptions(LabelCategories.Phone, contact.Phones.Select(p => p.Kind));
        EmailKindOptions = BuildOptions(LabelCategories.Email, contact.Emails.Select(e => e.Kind));
        AddressKindOptions = BuildOptions(LabelCategories.Address, contact.Addresses.Select(a => a.Kind));
        Phones.CollectionChanged += (_, e) => Hook(e);
        Emails.CollectionChanged += (_, e) => Hook(e);
        Addresses.CollectionChanged += (_, e) => Hook(e);

        _kind = string.IsNullOrWhiteSpace(contact.Kind) ? ContactKinds.Person : contact.Kind;
        _salutation = contact.Salutation ?? "";
        _title = contact.Title ?? "";
        _firstName = contact.FirstName ?? "";
        _lastName = contact.LastName ?? "";
        _company = contact.Company ?? "";
        _jobTitle = contact.JobTitle ?? "";
        _department = contact.Department ?? "";
        _statusCode = contact.StatusCode;
        _referredBy = contact.ReferredBy ?? "";
        _lastResult = contact.LastResult ?? "";

        foreach (var p in contact.Phones) Phones.Add(new PhoneEdit(p.Kind, PhoneKindOptions) { Number = p.Number });
        foreach (var e in contact.Emails) Emails.Add(new EmailEdit(e.Kind, EmailKindOptions) { Address = e.Address });
        foreach (var a in contact.Addresses)
            Addresses.Add(new AddressEdit(a.Kind, AddressKindOptions) { Street = a.Street ?? "", Zip = a.Zip ?? "", City = a.City ?? "", Country = a.Country ?? "" });
        foreach (var p in contact.ContactPersons)
            Persons.Add(new PersonEdit { Name = p.Name, JobTitle = p.JobTitle ?? "", Phone = p.Phone ?? "", Email = p.Email ?? "", Note = p.Note ?? "" });
        foreach (var t in contact.Tags) Tags.Add(new TagEdit(t));

        // A new contact starts with one empty row per list, so the form shows where to type. Each row starts with the default label of its list.
        if (IsNew)
        {
            AddPhone();
            AddEmail();
            AddAddress();
        }
    }

    public bool IsNew { get; }
    public long ContactId => _source.Id;
    public IReadOnlyList<Status> Statuses { get; }

    public List<string> KnownTags { get; }

    /// <summary>Items of the status combo: the statuses, then (when new statuses can be created) the entry "Neuer Status …".</summary>
    public ObservableCollection<Status> StatusOptions { get; } = new();

    /// <summary>Raised when the user picked "Neuer Status …"; the dialog opens the small create form.</summary>
    public event EventHandler? NewStatusRequested;

    partial void OnStatusCodeChanged(string? value)
    {
        if (value != NewStatusCode || _resettingStatus) return;
        // The pseudo entry is not a value: put the previous selection back and ask for the new status.
        _resettingStatus = true;
        try { StatusCode = _lastRealStatus; }
        finally { _resettingStatus = false; }
        NewStatusRequested?.Invoke(this, EventArgs.Empty);
    }

    private string? _lastRealStatus;

    /// <summary>Suggests a code from the label: its letters and digits, upper case, at most 3 characters, not yet used.</summary>
    public string SuggestStatusCode(string label)
    {
        var letters = new string((label ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        var code = letters.Length > 3 ? letters[..3] : letters;
        if (code.Length == 0) return "";
        var candidate = code;
        for (var n = 2; StatusOptions.Any(s => string.Equals(s.Code, candidate, StringComparison.OrdinalIgnoreCase)); n++)
            candidate = code[..Math.Min(code.Length, 3)] + n;
        return candidate;
    }

    /// <summary>
    /// Creates the status through <see cref="StatusService"/> (all rules live there) and selects it. Returns null on success,
    /// otherwise the German message to show in the form.
    /// </summary>
    public async Task<string?> CreateStatusAsync(string code, string label, string color)
    {
        if (_statusService is null) return L10n.Get("Editor.NewStatusUnavailable");
        code = (code ?? "").Trim().ToUpperInvariant();
        if (StatusOptions.Any(s => s.Code != NewStatusCode && string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase)))
            return L10n.Format("Status.Exists", code);
        try
        {
            var next = StatusOptions.Where(s => s.Code != NewStatusCode).Select(s => s.Sort).DefaultIfEmpty(0).Max() + 1;
            var status = new Status { Code = code, Label = (label ?? "").Trim(), Color = (color ?? "").Trim(), Sort = next };
            await _statusService.SaveAsync(status);
            status.Color = status.Color.ToUpperInvariant();
            StatusChanges.Raise();   // the list page reloads its filter chips next time
            StatusOptions.Insert(StatusOptions.Count - 1, status);
            StatusCode = code;
            return null;
        }
        catch (RegardValidationException ex)
        {
            return Regard.Core.UserMessages.Describe(ex);
        }
    }

    /// <summary>The built-in salutations in the language of the UI (Mr, Ms, Mx / Herr, Frau, Divers). The box is editable: anything else may be typed.</summary>
    public IReadOnlyList<string> SalutationOptions { get; } = Regard.Core.Labels.SalutationChoices();

    /// <summary>Where the keyboard focus starts: the first name of a person, the company of a company.</summary>
    public EditorFocus InitialFocus => Kind == ContactKinds.Company ? EditorFocus.Company : EditorFocus.FirstName;

    public IReadOnlyList<ContactKindOption> Kinds { get; } =
    [
        new(ContactKinds.Person, L10n.Get("Editor.Kind.Person")),
        new(ContactKinds.Company, L10n.Get("Editor.Kind.Company")),
    ];

    // ---- labels of phone numbers, email addresses and addresses ----

    /// <summary>The pick list of the phone label combos of this editor (the rows of the template bind to their own <see cref="LabeledEdit.KindOptions"/>, which is this list).</summary>
    public ObservableCollection<Choice> PhoneKindOptions { get; }
    public ObservableCollection<Choice> EmailKindOptions { get; }
    public ObservableCollection<Choice> AddressKindOptions { get; }

    /// <summary>Raised when the user picked "New label …" in a row; the dialog asks for the name and calls <see cref="CreateLabelAsync"/>.</summary>
    public event EventHandler<NewLabelRequest>? NewLabelRequested;

    private ObservableCollection<Choice> BuildOptions(string category, IEnumerable<string> usedKeys)
    {
        var list = new ObservableCollection<Choice>(Choices.Labels(_labels, category));
        // a label the contact has but the list hides (or an old key the table does not know) must stay selectable for this contact
        foreach (var key in usedKeys.Where(k => !string.IsNullOrEmpty(k)).Distinct())
            if (list.All(c => c.Key != key)) list.Add(new Choice(key, _labels.Display(category, key)));
        if (_labelService is not null) list.Add(new Choice(NewLabelKey, L10n.Get("Editor.NewLabelItem")));
        return list;
    }

    private ObservableCollection<Choice> OptionsFor(string category) => category switch
    {
        LabelCategories.Phone => PhoneKindOptions,
        LabelCategories.Email => EmailKindOptions,
        _ => AddressKindOptions,
    };

    private void Hook(NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is null) return;
        foreach (var row in e.NewItems.OfType<LabeledEdit>())
            row.NewLabelRequested += (_, _) => NewLabelRequested?.Invoke(this, new NewLabelRequest(row.Category, row));
    }

    /// <summary>
    /// Creates the label through <see cref="LabelService"/> (all rules live there; a name that exists already selects that label), offers it in the
    /// list and selects it in <paramref name="row"/>. Returns null on success, otherwise the message to show in the form.
    /// </summary>
    public async Task<string?> CreateLabelAsync(string category, string name, LabeledEdit row)
    {
        if (_labelService is null) return L10n.Get("Editor.NewLabelUnavailable");
        try
        {
            var entry = await _labelService.GetOrCreateAsync(category, name);
            var options = OptionsFor(category);
            if (options.All(o => o.Key != entry.Key))
                options.Insert(options.Count > 0 && options[^1].Key == NewLabelKey ? options.Count - 1 : options.Count, new Choice(entry.Key, entry.DisplayLabel));
            row.Kind = entry.Key;
            return null;
        }
        catch (RegardValidationException ex)
        {
            return Regard.Core.UserMessages.Describe(ex);
        }
    }

    public bool HasError => Error is not null;
    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));

    public string WindowTitle => IsNew ? L10n.Get("Editor.TitleNew") : L10n.Get("Editor.TitleEdit");

    [ObservableProperty] private string _kind;
    [ObservableProperty] private string _salutation;
    [ObservableProperty] private string _title;
    [ObservableProperty] private string _firstName;
    [ObservableProperty] private string _lastName;
    [ObservableProperty] private string _company;
    [ObservableProperty] private string _jobTitle;
    [ObservableProperty] private string _department;
    [ObservableProperty] private string? _statusCode;

    // Called before the field changes: StatusCode still holds the selection that "Neuer Status …" replaces.
    partial void OnStatusCodeChanging(string? value)
    {
        if (value == NewStatusCode && !_resettingStatus) _lastRealStatus = StatusCode;
    }
    [ObservableProperty] private string _referredBy;
    [ObservableProperty] private string _lastResult;
    [ObservableProperty] private string? _error;

    public ObservableCollection<PhoneEdit> Phones { get; } = new();
    public ObservableCollection<EmailEdit> Emails { get; } = new();
    public ObservableCollection<AddressEdit> Addresses { get; } = new();
    public ObservableCollection<PersonEdit> Persons { get; } = new();
    public ObservableCollection<TagEdit> Tags { get; } = new();

    /// <summary>New rows start with the default label of their list (Settings › Labels).</summary>
    public void AddPhone() => Phones.Add(new PhoneEdit(_labels.DefaultKey(LabelCategories.Phone), PhoneKindOptions));
    public void AddEmail() => Emails.Add(new EmailEdit(_labels.DefaultKey(LabelCategories.Email), EmailKindOptions));
    public void AddAddress() => Addresses.Add(new AddressEdit(_labels.DefaultKey(LabelCategories.Address), AddressKindOptions));
    public void AddPerson() => Persons.Add(new PersonEdit());
    public void AddTag(string name = "") => Tags.Add(new TagEdit(name));

    /// <summary>Null when valid, else the message: at least one field must be filled (no single field is required).</summary>
    public string? Validate() => ContactService.HasContent(ToContact()) ? null : L10n.Get("Editor.NeedOneField");

    private static string? N(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Builds the Core contact from the form. Empty rows are dropped; the ids of the original are kept (Core rewrites the children).</summary>
    public Contact ToContact()
    {
        var c = new Contact
        {
            Id = _source.Id,
            Kind = Kind,
            Salutation = N(Salutation), Title = N(Title), FirstName = N(FirstName), LastName = N(LastName), Company = N(Company),
            JobTitle = N(JobTitle), Department = N(Department), StatusCode = N(StatusCode), ReferredBy = N(ReferredBy), LastResult = N(LastResult),
            CreatedAt = _source.CreatedAt, UpdatedAt = _source.UpdatedAt, DeletedAt = _source.DeletedAt, LegacyId = _source.LegacyId,
        };
        foreach (var p in Phones.Where(p => N(p.Number) != null)) c.Phones.Add(new Phone { Kind = p.Kind, Number = p.Number.Trim() });
        foreach (var e in Emails.Where(e => N(e.Address) != null)) c.Emails.Add(new Email { Kind = e.Kind, Address = e.Address.Trim() });
        foreach (var a in Addresses.Where(a => N(a.Street) != null || N(a.Zip) != null || N(a.City) != null || N(a.Country) != null))
            c.Addresses.Add(new Address { Kind = a.Kind, Street = N(a.Street), Zip = N(a.Zip), City = N(a.City), Country = N(a.Country) });
        foreach (var p in Persons.Where(p => N(p.Name) != null))
            c.ContactPersons.Add(new ContactPerson { Name = p.Name.Trim(), JobTitle = N(p.JobTitle), Phone = N(p.Phone), Email = N(p.Email), Note = N(p.Note) });
        foreach (var t in Tags.Select(t => N(t.Name)).Where(t => t != null).Distinct(StringComparer.OrdinalIgnoreCase))
            c.Tags.Add(t!);
        return c;
    }

    /// <summary>Validates and saves (create or update with one "Kontakt geändert" history entry). Returns the contact id, or null when invalid or failed (see <see cref="Error"/>).</summary>
    public async Task<long?> SaveAsync()
    {
        Error = Validate();
        if (Error is not null) return null;
        try
        {
            var contact = ToContact();
            if (IsNew) return await _service.CreateAsync(contact);
            await _service.UpdateAsync(contact);
            return contact.Id;
        }
        catch (Exception ex)
        {
            Error = Regard.Core.UserMessages.Describe(ex);
            return null;
        }
    }
}
