namespace Regard.Core;

// Values that are stored in the database. They are language-neutral keys; the words the user sees come from Labels (the string tables).

public static class ContactKinds
{
    public const string Person = "person";
    public const string Company = "company";
}

public static class AddressKinds
{
    public const string Business = "business";
    public const string Private = "private";
    public const string Invoice = "invoice";
    public const string Delivery = "delivery";
    public static readonly string[] All = { Business, Private, Invoice, Delivery };
}

public static class PhoneKinds
{
    public const string Business = "business";
    public const string Mobile = "mobile";
    public const string Fax = "fax";
    public const string Private = "private";
    public const string Central = "central";
    public static readonly string[] All = { Business, Mobile, Fax, Private, Central };
}

public static class EmailKinds
{
    public const string Business = "business";
    public const string Private = "private";
    public static readonly string[] All = { Business, Private };
}

/// <summary>The three kinds of things that carry a label (their stored <c>kind</c> column holds the key of a label).</summary>
public static class LabelCategories
{
    public const string Phone = "phone";
    public const string Email = "email";
    public const string Address = "address";
    public static readonly string[] All = { Phone, Email, Address };

    /// <summary>The canonical category for what a person types ("phone", "E-Mail", "address"); null when it is none of them.</summary>
    public static string? Parse(string? text)
    {
        var t = (text ?? "").Trim().ToLowerInvariant();
        return t switch
        {
            "phone" or "telefon" or "tel" => Phone,
            "email" or "email" or "mail" => Email,
            "address" or "adresse" => Address,
            _ => null,
        };
    }

    /// <summary>The words of the built-in labels of a category (their keys), in the order the settings show them.</summary>
    public static string[] BuiltinKeys(string category) => category switch
    {
        Phone => PhoneKinds.All,
        Email => EmailKinds.All,
        Address => AddressKinds.All,
        _ => [],
    };

    /// <summary>Prefix of the string table keys of the built-in labels of a category.</summary>
    public static string WordPrefix(string category) => category switch
    {
        Phone => "Phone.Kind.",
        Email => "Email.Kind.",
        _ => "Address.Kind.",
    };
}

public static class ActivityTypes
{
    public const string Meeting = "meeting";
    public const string Call = "call";
    public const string Task = "task";
    public static readonly string[] All = { Meeting, Call, Task };
}

public static class Priorities
{
    public const string Low = "low";
    public const string Normal = "normal";
    public const string High = "high";
    public static readonly string[] All = { Low, Normal, High };
}

public static class HistoryTypes
{
    public const string Call = "call";
    public const string Meeting = "meeting";
    public const string Visit = "visit";
    public const string Letter = "letter";
    public const string Email = "email";
    public const string Note = "note";
    public const string Task = "task";
    public const string Other = "other";
    public static readonly string[] All = { Call, Meeting, Visit, Letter, Email, Note, Task, Other };

    /// <summary>Types that count as "reached" for the "last reached" column.</summary>
    public static readonly string[] Reached = { Call, Meeting, Visit, Letter, Email };
}

public static class OwnerTypes
{
    public const string Activity = "activity";
    public const string History = "history";
}

/// <summary>Codes of the statuses a new database starts with (see <see cref="StatusLabels"/> for their keys and names).</summary>
public static class StatusCodes
{
    public const string Customer = "CUS";
    public const string Prospect = "PRO";
    public const string Supplier = "SUP";
    public const string Partner = "PAR";
    public const string Other = "OTH";
    /// <summary>Former name of <see cref="Customer"/>, kept until the app tests use the new one.</summary>
    public const string User = Customer;
}

/// <summary>Subjects of the history entries Regard writes itself. Written in the language in effect when the entry is made.</summary>
public static class HistoryTexts
{
    private static readonly System.Globalization.CultureInfo[] Languages =
        { System.Globalization.CultureInfo.GetCultureInfo("en"), System.Globalization.CultureInfo.GetCultureInfo("de") };

    public static string ContactChanged => Localization.Loc.Get("History.ContactChanged");
    public static string ContactsMerged => Localization.Loc.Get("History.ContactsMerged");
    public static string EmailWritten => Localization.Loc.Get("History.EmailWritten");

    /// <summary>"Contact changed" in every language of the string tables (entries made under another language setting still count).</summary>
    public static string[] ContactChangedInAllLanguages =>
        Languages.Select(l => Localization.Loc.Get("History.ContactChanged", l)).Distinct().ToArray();
}
