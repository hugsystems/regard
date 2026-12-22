using System.Text.Json;
using System.Text.Json.Serialization;

namespace Regard.Core.Search;

public enum ContactField { Plz, Name, Firma, Ort, Status, Telefon, Email, Schlagwort }

public enum ConditionOperator { BeginsWith, Contains, Equals, IsEmpty }

public enum ContactSortColumn { Company, Name, Zip, City, Status, Phone, LastReached }

public sealed record ContactCondition(ContactField Field, ConditionOperator Operator, string Value);

/// <summary>Quick text, status chips (OR), structured conditions (AND) and sort order of the contact list.</summary>
public sealed class ContactQuery
{
    /// <summary>Quick search over everything (FTS5, prefix match per word, all words must match).</summary>
    public string? QuickText { get; set; }

    /// <summary>Status chips: contact matches if its status is any of these codes. Empty = no status filter.</summary>
    public List<string> StatusCodes { get; set; } = new();

    /// <summary>Structured conditions, AND-combined with each other and with the text and status filters.</summary>
    public List<ContactCondition> Conditions { get; set; } = new();

    public ContactSortColumn SortBy { get; set; } = ContactSortColumn.Name;
    public bool Descending { get; set; }

    /// <summary>Lists the recycle bin instead of live contacts. Not part of saved searches.</summary>
    [JsonIgnore]
    public bool DeletedOnly { get; set; }
}

/// <summary>Saved-search filters are stored as JSON text.</summary>
public static class ContactQuerySerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string ToJson(ContactQuery query) => JsonSerializer.Serialize(query, Options);

    public static ContactQuery FromJson(string json) =>
        JsonSerializer.Deserialize<ContactQuery>(json, Options) ?? new ContactQuery();
}
