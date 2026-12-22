using System.Text.Json.Serialization;

namespace Regard.Core.Models;

public sealed class Phone
{
    public long Id { get; set; }
    /// <summary>Key of the label ("business", "mobile", ... or "custom-N" for a label the user made).</summary>
    public string Kind { get; set; } = PhoneKinds.Business;
    public string Number { get; set; } = "";
    /// <summary>Digits only (+49 becomes 0); filled by the service on save.</summary>
    public string Normalized { get; set; } = "";
    /// <summary>The label text for <see cref="Kind"/> as <see cref="Services.ContactService"/> read it; null for a contact that was not read from the database.</summary>
    [JsonIgnore] public string? KindLabel { get; set; }
    /// <summary>The label to show: the text from the label table, else the word of a built-in key, else the key itself.</summary>
    [JsonIgnore] public string DisplayKind => KindLabel ?? Labels.PhoneKind(Kind);
}

public sealed class Email
{
    public long Id { get; set; }
    public string Kind { get; set; } = EmailKinds.Business;
    public string Address { get; set; } = "";
    [JsonIgnore] public string? KindLabel { get; set; }
    [JsonIgnore] public string DisplayKind => KindLabel ?? Labels.EmailKind(Kind);
}

public sealed class Address
{
    public long Id { get; set; }
    public string Kind { get; set; } = AddressKinds.Business;
    [JsonIgnore] public string? KindLabel { get; set; }
    [JsonIgnore] public string DisplayKind => KindLabel ?? Labels.AddressKind(Kind);
    public string? Street { get; set; }
    public string? Zip { get; set; }
    public string? City { get; set; }
    public string? Country { get; set; }
}

public sealed class ContactPerson
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? JobTitle { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Note { get; set; }
}

public sealed class Contact
{
    public long Id { get; set; }
    public string Kind { get; set; } = ContactKinds.Person;
    public string? Salutation { get; set; }
    public string? Title { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Company { get; set; }
    public string? JobTitle { get; set; }
    public string? Department { get; set; }
    public string? StatusCode { get; set; }
    public string? ReferredBy { get; set; }
    public string? LastResult { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public string? LegacyId { get; set; }

    public List<Phone> Phones { get; set; } = new();
    public List<Email> Emails { get; set; } = new();
    public List<Address> Addresses { get; set; } = new();
    public List<ContactPerson> ContactPersons { get; set; } = new();
    public List<string> Tags { get; set; } = new();
}

public sealed record TagInfo(long Id, string Name, int Count);

public sealed class Status
{
    public string Code { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>Badge color as #RRGGBB.</summary>
    public string Color { get; set; } = "#546E7A";
    public int Sort { get; set; }
    /// <summary>Key of a status a new database starts with ("customer", ...); null for statuses the user created. Never set by the user.</summary>
    public string? BuiltinKey { get; set; }

    /// <summary>The label to show: translated while <see cref="Label"/> is still the original name of a built-in status, else <see cref="Label"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayLabel => StatusLabels.Display(BuiltinKey, Label);
}

/// <summary>One label (kind) of phone numbers, email addresses or addresses: see <c>LabelService</c>.</summary>
public sealed class LabelEntry
{
    public long Id { get; set; }
    /// <summary><see cref="LabelCategories"/>: phone, email or address.</summary>
    public string Category { get; set; } = "";
    /// <summary>What contacts store: the key of a built-in label ("mobile") or "custom-N" for a user label. Never changes.</summary>
    public string Key { get; set; } = "";
    /// <summary>The name as stored (what the user typed, or the English original of a built-in label).</summary>
    public string Label { get; set; } = "";
    /// <summary>Key of the built-in label this entry started as; null for a label the user created.</summary>
    public string? BuiltinKey { get; set; }
    public int Sort { get; set; }
    public bool Hidden { get; set; }
    public bool IsDefault { get; set; }

    public bool IsBuiltin => !string.IsNullOrEmpty(BuiltinKey);

    /// <summary>The name to show: translated while a built-in label still has its original name, else <see cref="Label"/>.</summary>
    [JsonIgnore] public string DisplayLabel => LabelNames.Display(Category, BuiltinKey, Label);
}

/// <summary>A label with the number of phone numbers, email addresses or addresses (deleted contacts included) that use it.</summary>
public sealed record LabelUsage(LabelEntry Label, int UseCount)
{
    /// <summary>Only a label of the user that nothing uses and that is not the default can be deleted; everything else can be hidden.</summary>
    public bool CanDelete => !Label.IsBuiltin && UseCount == 0 && !Label.IsDefault;
}

public sealed class Activity
{
    public long Id { get; set; }
    public string Type { get; set; } = ActivityTypes.Task;
    public string Subject { get; set; } = "";
    public string? Details { get; set; }
    public string? Location { get; set; }
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset? End { get; set; }
    public bool AllDay { get; set; }
    public string Priority { get; set; } = Priorities.Normal;
    public DateTimeOffset? DoneAt { get; set; }
    public string? Result { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public List<long> ContactIds { get; set; } = new();

    public bool IsDone => DoneAt != null;
}

public enum TaskBucket
{
    /// <summary>All open (not completed) activities.</summary>
    Open,
    /// <summary>Open, starting before today 00:00.</summary>
    Overdue,
    /// <summary>Open, starting today.</summary>
    Today,
    /// <summary>Open, starting on one of the next seven days after today.</summary>
    Next7Days,
    /// <summary>Open, starting later than the next seven days.</summary>
    Later,
}

public sealed class HistoryEntry
{
    public long Id { get; set; }
    public long ContactId { get; set; }
    public string Type { get; set; } = HistoryTypes.Note;
    public DateTimeOffset OccurredAt { get; set; }
    public string Subject { get; set; } = "";
    public string? Details { get; set; }
    public long? ActivityId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class Note
{
    public long Id { get; set; }
    public long ContactId { get; set; }
    public string Text { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed record Attachment
{
    public long Id { get; init; }
    public string OwnerType { get; init; } = OwnerTypes.History;
    public long OwnerId { get; init; }
    public string FileName { get; init; } = "";
    public string StoredName { get; init; } = "";
    public long Size { get; init; }
    public string Sha256 { get; init; } = "";
    public DateTimeOffset CreatedAt { get; init; }
}

public sealed record SavedSearch(long Id, string Name, Search.ContactQuery Query);

/// <summary>One flat row of the contact list.</summary>
public sealed record ContactListRow
{
    public long Id { get; init; }
    public string? Company { get; init; }
    public string DisplayName { get; init; } = "";
    /// <summary>"Last, First" of the person only; empty for a company without a person (unlike <see cref="DisplayName"/> never the company).</summary>
    public string PersonName { get; init; } = "";
    public string? Zip { get; init; }
    public string? City { get; init; }
    public string? StatusCode { get; init; }
    /// <summary>The label to show (a built-in status in the language of the user, see <see cref="StatusLabels"/>).</summary>
    public string? StatusLabel { get; init; }
    /// <summary>The label as stored (language-neutral; what the command line puts into JSON).</summary>
    public string? StatusStoredLabel { get; init; }
    /// <summary>Key of a built-in status ("customer", ...), null for a status the user created.</summary>
    public string? StatusBuiltinKey { get; init; }
    public string? StatusColor { get; init; }
    public string? MainPhone { get; init; }
    public string? MainEmail { get; init; }
    /// <summary>Key of the label of <see cref="MainPhone"/> (language-neutral; what the command line puts into JSON).</summary>
    public string? MainPhoneKind { get; init; }
    public string? MainEmailKind { get; init; }
    /// <summary>The label of <see cref="MainPhone"/> to show (the text from the label table).</summary>
    [JsonIgnore] public string? MainPhoneLabel { get; init; }
    [JsonIgnore] public string? MainEmailLabel { get; init; }
    public DateTimeOffset? LastReached { get; init; }
}
