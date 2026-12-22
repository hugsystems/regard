using Microsoft.Data.Sqlite;
using Regard.Core.Data;
using Regard.Core.Models;
using Regard.Core.Search;
using Regard.Core.Services;
using Regard.Localization;

namespace Regard.Core.Quality;

/// <param name="FieldSource">Field name (see <see cref="MergeFields"/>) → id of the contact whose value wins.
/// A field that is not listed keeps the value of <paramref name="KeepId"/>; when that is blank, the first non-blank value of
/// <paramref name="MergeIds"/> (in the given order) fills it. Preview and merge use the same rule.</param>
public sealed record MergePlan(long KeepId, IReadOnlyList<long> MergeIds, IReadOnlyDictionary<string, long> FieldSource);

public sealed record MergeField(string Name, string Label, IReadOnlyDictionary<long, string?> Values, long SelectedSource);

public sealed record MergePreview(IReadOnlyList<MergeField> Fields);

/// <summary>The scalar contact fields a merge can choose per contact, with stable names (case-insensitive; "-" and "_" are ignored).</summary>
public static class MergeFields
{
    public const string Kind = "Kind", Salutation = "Salutation", Title = "Title", FirstName = "FirstName", LastName = "LastName",
        Company = "Company", JobTitle = "JobTitle", Department = "Department", Status = "Status", ReferredBy = "ReferredBy",
        LastResult = "LastResult";

    internal sealed record Def(string Name, string Label, Func<Contact, string?> Get, Action<Contact, string?> Set);

    internal static readonly IReadOnlyList<Def> Definitions =
    [
        new(Kind, "Merge.Field.Kind", c => c.Kind, (c, v) => c.Kind = v ?? ContactKinds.Person),
        new(Salutation, "Merge.Field.Salutation", c => c.Salutation, (c, v) => c.Salutation = v),
        new(Title, "Merge.Field.Title", c => c.Title, (c, v) => c.Title = v),
        new(FirstName, "Merge.Field.FirstName", c => c.FirstName, (c, v) => c.FirstName = v),
        new(LastName, "Merge.Field.LastName", c => c.LastName, (c, v) => c.LastName = v),
        new(Company, "Merge.Field.Company", c => c.Company, (c, v) => c.Company = v),
        new(JobTitle, "Merge.Field.JobTitle", c => c.JobTitle, (c, v) => c.JobTitle = v),
        new(Department, "Merge.Field.Department", c => c.Department, (c, v) => c.Department = v),
        new(Status, "Merge.Field.Status", c => c.StatusCode, (c, v) => c.StatusCode = v),
        new(ReferredBy, "Merge.Field.ReferredBy", c => c.ReferredBy, (c, v) => c.ReferredBy = v),
        new(LastResult, "Merge.Field.LastResult", c => c.LastResult, (c, v) => c.LastResult = v),
    ];

    public static IReadOnlyList<string> All { get; } = Definitions.Select(d => d.Name).ToList();

    /// <summary>The canonical name for "last-name", "lastname", "LastName" ...; null when unknown.</summary>
    public static string? Canonical(string? name)
    {
        static string Key(string s) => s.Replace("-", "").Replace("_", "").Trim();
        return name == null ? null : Definitions.FirstOrDefault(d => string.Equals(Key(d.Name), Key(name), StringComparison.OrdinalIgnoreCase))?.Name;
    }
}

/// <summary>
/// Merges duplicate contacts into one. Everything attached to the merged contacts moves to the kept one (phones, emails, addresses,
/// contact persons and tags without duplicates; history, notes, activity links and, through them, attachments). The merged contacts
/// go to the recycle bin and the kept contact gets one history entry "Contacts merged". One transaction: all or nothing.
/// </summary>
public sealed class ContactMergeService
{
    private readonly RegardDatabase _db;
    private readonly TimeProvider _time;

    public ContactMergeService(RegardDatabase db, TimeProvider? time = null)
    {
        _db = db;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Every field with the value of each involved contact and the source that would win.</summary>
    public async Task<MergePreview> PreviewAsync(MergePlan plan, CancellationToken ct = default)
    {
        var contacts = await LoadAndValidateAsync(plan, ct);
        var ids = AllIds(plan);
        var fields = new List<MergeField>();
        foreach (var def in MergeFields.Definitions)
        {
            var values = ids.ToDictionary(id => id, id => Normalize(def.Get(contacts[id])));
            fields.Add(new MergeField(def.Name, Loc.Get(def.Label), values, Winner(plan, def, contacts)));
        }
        return new MergePreview(fields);
    }

    public async Task MergeAsync(MergePlan plan, CancellationToken ct = default)
    {
        var contacts = await LoadAndValidateAsync(plan, ct);
        var keep = contacts[plan.KeepId];
        var nowDate = _time.GetLocalNow();
        var now = Iso.Format(nowDate);

        // scalar fields: pick every winner first (the values may come from the kept contact itself), then write them
        var chosen = MergeFields.Definitions.Select(d => (Def: d, Value: d.Get(contacts[Winner(plan, d, contacts)]))).ToList();
        foreach (var (def, value) in chosen) def.Set(keep, value);

        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

        await conn.ExecAsync("""
            UPDATE contact SET kind=@kind,salutation=@sal,title=@title,first_name=@first,last_name=@last,company=@company,
              job_title=@job,department=@dept,status_code=@status,referred_by=@ref,last_result=@lr,updated_at=@now WHERE id=@id
            """,
            ("kind", string.IsNullOrWhiteSpace(keep.Kind) ? ContactKinds.Person : keep.Kind), ("sal", Sql.Blank(keep.Salutation)),
            ("title", Sql.Blank(keep.Title)), ("first", Sql.Blank(keep.FirstName)),
            ("last", Sql.Blank(keep.LastName)), ("company", Sql.Blank(keep.Company)), ("job", Sql.Blank(keep.JobTitle)),
            ("dept", Sql.Blank(keep.Department)), ("status", Sql.Blank(keep.StatusCode)), ("ref", Sql.Blank(keep.ReferredBy)),
            ("lr", Sql.Blank(keep.LastResult)), ("now", now), ("id", keep.Id));

        var phones = keep.Phones.Select(p => PhoneKey(p.Number, p.Normalized)).ToHashSet();
        var mails = keep.Emails.Select(e => e.Address.Trim().ToLowerInvariant()).ToHashSet();
        var addresses = keep.Addresses.Select(AddressKey).ToHashSet();
        var persons = keep.ContactPersons.Select(PersonKey).ToHashSet();

        foreach (var id in plan.MergeIds)
        {
            var m = contacts[id];
            foreach (var p in m.Phones) await MoveOrDropAsync(conn, "phone", p.Id, keep.Id, phones.Add(PhoneKey(p.Number, p.Normalized)));
            foreach (var e in m.Emails) await MoveOrDropAsync(conn, "email", e.Id, keep.Id, mails.Add(e.Address.Trim().ToLowerInvariant()));
            foreach (var a in m.Addresses) await MoveOrDropAsync(conn, "address", a.Id, keep.Id, addresses.Add(AddressKey(a)));
            foreach (var p in m.ContactPersons) await MoveOrDropAsync(conn, "contact_person", p.Id, keep.Id, persons.Add(PersonKey(p)));

            await conn.ExecAsync("INSERT OR IGNORE INTO contact_tag(contact_id,tag_id) SELECT @k, tag_id FROM contact_tag WHERE contact_id=@m",
                ("k", keep.Id), ("m", id));
            await conn.ExecAsync("DELETE FROM contact_tag WHERE contact_id=@m", ("m", id));

            await conn.ExecAsync("UPDATE history SET contact_id=@k WHERE contact_id=@m", ("k", keep.Id), ("m", id));
            await conn.ExecAsync("UPDATE note SET contact_id=@k WHERE contact_id=@m", ("k", keep.Id), ("m", id));
            await conn.ExecAsync("INSERT OR IGNORE INTO activity_contact(activity_id,contact_id) SELECT activity_id, @k FROM activity_contact WHERE contact_id=@m",
                ("k", keep.Id), ("m", id));
            await conn.ExecAsync("DELETE FROM activity_contact WHERE contact_id=@m", ("m", id));

            await conn.ExecAsync("UPDATE contact SET deleted_at=@now, updated_at=@now WHERE id=@id", ("now", now), ("id", id));
            // a merged contact is out of every search (its data lives on at the kept contact); restoring it from the bin rebuilds the row
            await conn.ExecAsync("DELETE FROM contact_fts WHERE rowid=@id", ("id", id));
        }

        await HistoryService.InsertAsync(conn, new HistoryEntry
        {
            ContactId = keep.Id, Type = HistoryTypes.Other, OccurredAt = nowDate, Subject = HistoryTexts.ContactsMerged,
            Details = string.Join(Environment.NewLine, plan.MergeIds.Select(id =>
                $"{ContactSearch.DisplayName(contacts[id])} (Nr. {id})")),
        }, now);

        await ContactSearchIndex.RebuildAsync(conn, keep.Id, ct);
        await conn.ExecAsync("DELETE FROM tag WHERE id NOT IN (SELECT tag_id FROM contact_tag)");
        await tx.CommitAsync(ct);
    }

    // ---- helpers ----

    private static List<long> AllIds(MergePlan plan) => new[] { plan.KeepId }.Concat(plan.MergeIds).ToList();

    private static string? Normalize(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static long Winner(MergePlan plan, MergeFields.Def def, Dictionary<long, Contact> contacts)
    {
        var listed = plan.FieldSource?.Where(p => MergeFields.Canonical(p.Key) == def.Name).ToList();
        if (listed is { Count: > 0 }) return listed[^1].Value;
        if (Normalize(def.Get(contacts[plan.KeepId])) != null) return plan.KeepId;
        foreach (var id in plan.MergeIds)
            if (Normalize(def.Get(contacts[id])) != null) return id;
        return plan.KeepId;
    }

    private static async Task MoveOrDropAsync(SqliteConnection conn, string table, long rowId, long keepId, bool isNew)
    {
        // table names are fixed literals of this class, never user input
        if (isNew) await conn.ExecAsync($"UPDATE {table} SET contact_id=@k WHERE id=@id", ("k", keepId), ("id", rowId));
        else await conn.ExecAsync($"DELETE FROM {table} WHERE id=@id", ("id", rowId));
    }

    private static string PhoneKey(string number, string normalized) =>
        normalized.Length > 0 ? normalized : TextFold.NormalizePhone(number) is { Length: > 0 } n ? n : number.Trim();

    private static string AddressKey(Address a) =>
        string.Join('|', TextFold.Fold(a.Street).Trim(), TextFold.Fold(a.Zip).Trim(), TextFold.Fold(a.City).Trim());

    private static string PersonKey(ContactPerson p) => TextFold.Fold(p.Name).Trim();

    private async Task<Dictionary<long, Contact>> LoadAndValidateAsync(MergePlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.MergeIds == null || plan.MergeIds.Count == 0)
            throw RegardValidationException.Of("Merge.Error.Empty");
        if (plan.MergeIds.Contains(plan.KeepId))
            throw RegardValidationException.Of("Merge.Error.KeepInMerge");
        if (plan.MergeIds.Distinct().Count() != plan.MergeIds.Count)
            throw RegardValidationException.Of("Merge.Error.Duplicate");

        var contacts = new Dictionary<long, Contact>();
        var contactService = new ContactService(_db, _time);
        foreach (var id in AllIds(plan))
        {
            var c = await contactService.GetAsync(id, ct)
                ?? throw RegardValidationException.Missing("Merge.Error.NotFound", id);
            if (c.DeletedAt != null)
                throw RegardValidationException.Of("Merge.Error.Deleted", id);
            contacts[id] = c;
        }

        foreach (var (field, source) in plan.FieldSource ?? new Dictionary<string, long>())
        {
            if (MergeFields.Canonical(field) == null)
                throw RegardValidationException.Of("Merge.Error.Field", field, string.Join(", ", MergeFields.All));
            if (!contacts.ContainsKey(source))
                throw RegardValidationException.Of("Merge.Error.Source", source);
        }
        return contacts;
    }
}
