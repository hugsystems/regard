using Microsoft.Data.Sqlite;
using Regard.Core.Data;
using Regard.Core.Models;
using Regard.Core.Search;

namespace Regard.Core.Services;

/// <summary>Contact CRUD including phones, emails, addresses, contact persons and tags; soft delete with restore.</summary>
public sealed class ContactService
{
    private readonly RegardDatabase _db;
    private readonly TimeProvider _time;

    public ContactService(RegardDatabase db, TimeProvider? time = null)
    {
        _db = db;
        _time = time ?? TimeProvider.System;
    }

    public async Task<long> CreateAsync(Contact contact, CancellationToken ct = default)
    {
        var now = Iso.Format(_time.GetLocalNow());
        await using var conn = await _db.OpenConnectionAsync(ct);
        await ValidateAsync(conn, contact, ct);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        var id = await conn.InsertAsync("""
            INSERT INTO contact(kind,salutation,title,first_name,last_name,company,job_title,department,status_code,referred_by,last_result,created_at,updated_at,legacy_id)
            VALUES(@kind,@sal,@title,@first,@last,@company,@job,@dept,@status,@ref,@lr,@now,@now,@legacy)
            """, Fields(contact, now));
        await WriteChildrenAsync(conn, id, contact);
        await ContactSearchIndex.RebuildAsync(conn, id, ct);
        await RemoveUnusedTagsAsync(conn);
        await tx.CommitAsync(ct);
        contact.Id = id;
        return id;
    }

    public async Task<Contact?> GetAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        Contact? c;
        await using (var cmd = conn.Cmd("""
            SELECT id,kind,salutation,title,first_name,last_name,company,job_title,department,status_code,referred_by,last_result,created_at,updated_at,deleted_at,legacy_id
            FROM contact WHERE id=@id
            """, ("id", id)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return null;
            c = new Contact
            {
                Id = r.GetInt64(0), Kind = r.GetString(1), Salutation = r.Str(2), Title = r.Str(3), FirstName = r.Str(4),
                LastName = r.Str(5), Company = r.Str(6), JobTitle = r.Str(7), Department = r.Str(8), StatusCode = r.Str(9),
                ReferredBy = r.Str(10), LastResult = r.Str(11), CreatedAt = r.Date(12), UpdatedAt = r.Date(13),
                DeletedAt = r.DateN(14), LegacyId = r.Str(15),
            };
        }

        // the text of each label (a key the table does not know stays as it is)
        var names = await LabelService.DisplayMapAsync(conn, ct);
        string? Name(string category, string kind) => names.TryGetValue((category, kind), out var n) ? n : null;

        await using (var cmd = conn.Cmd("SELECT id,kind,number,normalized FROM phone WHERE contact_id=@id ORDER BY id", ("id", id)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                c.Phones.Add(new Phone { Id = r.GetInt64(0), Kind = r.GetString(1), Number = r.GetString(2), Normalized = r.GetString(3), KindLabel = Name(LabelCategories.Phone, r.GetString(1)) });

        await using (var cmd = conn.Cmd("SELECT id,kind,address FROM email WHERE contact_id=@id ORDER BY id", ("id", id)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                c.Emails.Add(new Email { Id = r.GetInt64(0), Kind = r.GetString(1), Address = r.GetString(2), KindLabel = Name(LabelCategories.Email, r.GetString(1)) });

        await using (var cmd = conn.Cmd("SELECT id,kind,street,zip,city,country FROM address WHERE contact_id=@id ORDER BY id", ("id", id)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                c.Addresses.Add(new Address { Id = r.GetInt64(0), Kind = r.GetString(1), Street = r.Str(2), Zip = r.Str(3), City = r.Str(4), Country = r.Str(5), KindLabel = Name(LabelCategories.Address, r.GetString(1)) });

        await using (var cmd = conn.Cmd("SELECT id,name,job_title,phone,email,note FROM contact_person WHERE contact_id=@id ORDER BY id", ("id", id)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                c.ContactPersons.Add(new ContactPerson { Id = r.GetInt64(0), Name = r.GetString(1), JobTitle = r.Str(2), Phone = r.Str(3), Email = r.Str(4), Note = r.Str(5) });

        await using (var cmd = conn.Cmd("SELECT t.name FROM contact_tag ct JOIN tag t ON t.id=ct.tag_id WHERE ct.contact_id=@id ORDER BY t.name", ("id", id)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                c.Tags.Add(r.GetString(0));

        return c;
    }

    /// <summary>
    /// Saves a user edit: updates the fields, replaces all children and (by default) writes one
    /// "Contact changed" history entry, not one per field.
    /// </summary>
    public async Task UpdateAsync(Contact contact, bool recordHistory = true, CancellationToken ct = default)
    {
        var nowDate = _time.GetLocalNow();
        var now = Iso.Format(nowDate);
        await using var conn = await _db.OpenConnectionAsync(ct);
        await ValidateAsync(conn, contact, ct);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

        var fields = Fields(contact, now).Append(("id", (object?)contact.Id)).ToArray();
        var rows = await conn.ExecAsync("""
            UPDATE contact SET kind=@kind,salutation=@sal,title=@title,first_name=@first,last_name=@last,company=@company,
              job_title=@job,department=@dept,status_code=@status,referred_by=@ref,last_result=@lr,updated_at=@now,legacy_id=@legacy
            WHERE id=@id
            """, fields);
        if (rows == 0) throw new KeyNotFoundException($"Contact {contact.Id} does not exist.");

        foreach (var table in new[] { "phone", "email", "address", "contact_person", "contact_tag" })
            await conn.ExecAsync($"DELETE FROM {table} WHERE contact_id=@id", ("id", contact.Id));
        await WriteChildrenAsync(conn, contact.Id, contact);
        await ContactSearchIndex.RebuildAsync(conn, contact.Id, ct);
        await RemoveUnusedTagsAsync(conn);

        if (recordHistory)
            await HistoryService.InsertAsync(conn, new HistoryEntry
            {
                ContactId = contact.Id, Type = HistoryTypes.Other, OccurredAt = nowDate, Subject = HistoryTexts.ContactChanged,
            }, now);
        await tx.CommitAsync(ct);
    }

    /// <summary>Soft delete (recycle bin).</summary>
    public async Task DeleteAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        await conn.ExecAsync("UPDATE contact SET deleted_at=@now WHERE id=@id AND deleted_at IS NULL",
            ("now", Iso.Format(_time.GetLocalNow())), ("id", id));
    }

    public async Task RestoreAsync(long id, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        await conn.ExecAsync("UPDATE contact SET deleted_at=NULL WHERE id=@id", ("id", id));
        await ContactSearchIndex.RebuildAsync(conn, id, ct);   // a merged contact's search row was removed
    }

    public Task<List<ContactListRow>> ListDeletedAsync(CancellationToken ct = default) =>
        new ContactSearch(_db).SearchAsync(new ContactQuery { DeletedOnly = true, SortBy = ContactSortColumn.Name }, ct);

    /// <summary>
    /// Permanent delete: the contact with its children, history, notes, the activities that are linked ONLY to this contact,
    /// and every attachment file that no row references any more. Activities shared with other contacts stay.
    /// </summary>
    public Task PurgeAsync(long id, CancellationToken ct = default) => PurgeCoreAsync(new[] { id }, ct);

    /// <summary>Empties the recycle bin (purges every deleted contact). Returns the number of purged contacts.</summary>
    public async Task<int> PurgeAllDeletedAsync(CancellationToken ct = default)
    {
        var ids = new List<long>();
        await using (var conn = await _db.OpenConnectionAsync(ct))
        await using (var cmd = conn.Cmd("SELECT id FROM contact WHERE deleted_at IS NOT NULL ORDER BY id"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) ids.Add(r.GetInt64(0));
        if (ids.Count > 0) await PurgeCoreAsync(ids, ct);
        return ids.Count;
    }

    private async Task PurgeCoreAsync(IReadOnlyList<long> ids, CancellationToken ct)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        var stored = new List<string>();
        await SecureStorage.EnableAsync(conn);
        await using (var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct))
        {
            foreach (var id in ids)
            {
                var historyIds = new List<long>();
                await using (var cmd = conn.Cmd("SELECT id FROM history WHERE contact_id=@id", ("id", id)))
                await using (var r = await cmd.ExecuteReaderAsync(ct))
                    while (await r.ReadAsync(ct)) historyIds.Add(r.GetInt64(0));
                foreach (var h in historyIds)
                    stored.AddRange(await AttachmentService.RemoveRowsAsync(conn, OwnerTypes.History, h, ct));

                var activityIds = new List<long>();
                await using (var cmd = conn.Cmd("""
                    SELECT activity_id FROM activity_contact WHERE contact_id=@id
                      AND activity_id NOT IN (SELECT activity_id FROM activity_contact WHERE contact_id <> @id)
                    """, ("id", id)))
                await using (var r = await cmd.ExecuteReaderAsync(ct))
                    while (await r.ReadAsync(ct)) activityIds.Add(r.GetInt64(0));
                foreach (var a in activityIds)
                {
                    stored.AddRange(await AttachmentService.RemoveRowsAsync(conn, OwnerTypes.Activity, a, ct));
                    await conn.ExecAsync("DELETE FROM activity WHERE id=@id", ("id", a));
                }

                await conn.ExecAsync("DELETE FROM contact_fts WHERE rowid=@id", ("id", id));
                await conn.ExecAsync("DELETE FROM contact WHERE id=@id", ("id", id));
            }
            await RemoveUnusedTagsAsync(conn);
            await tx.CommitAsync(ct);
        }
        await AttachmentService.DeleteUnreferencedFilesAsync(conn, _db.AttachmentsDir, stored, ct);
        // The text of the purged contacts must not survive in free pages, index segments or the WAL file (GDPR Art. 17).
        await SecureStorage.CompactAsync(conn);
    }

    private static Task<int> RemoveUnusedTagsAsync(SqliteConnection conn) =>
        conn.ExecAsync("DELETE FROM tag WHERE id NOT IN (SELECT tag_id FROM contact_tag)");

    public async Task<List<TagInfo>> GetTagsAsync(CancellationToken ct = default)
    {
        var list = new List<TagInfo>();
        await using var conn = await _db.OpenConnectionAsync(ct);
        await using var cmd = conn.Cmd("""
            SELECT t.id, t.name, COUNT(c.id) FROM tag t
            LEFT JOIN contact_tag ct ON ct.tag_id=t.id
            LEFT JOIN contact c ON c.id=ct.contact_id AND c.deleted_at IS NULL
            GROUP BY t.id, t.name ORDER BY t.name
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(new TagInfo(r.GetInt64(0), r.GetString(1), r.GetInt32(2)));
        return list;
    }

    /// <summary>
    /// True when at least one meaningful field is filled: first name, last name, company, a phone number, an email address, a line of an
    /// address, or a contact person. (Salutation, title, job title, status, tags and notes alone do not make a contact.)
    /// </summary>
    public static bool HasContent(Contact c)
    {
        ArgumentNullException.ThrowIfNull(c);
        static bool Filled(string? s) => !string.IsNullOrWhiteSpace(s);
        return Filled(c.FirstName) || Filled(c.LastName) || Filled(c.Company)
            || c.Phones.Any(p => Filled(p.Number))
            || c.Emails.Any(e => Filled(e.Address))
            || c.Addresses.Any(a => Filled(a.Street) || Filled(a.Zip) || Filled(a.City) || Filled(a.Country))
            || c.ContactPersons.Any(p => Filled(p.Name));
    }

    /// <summary>Rules for saving: at least one filled field, a known kind, and an existing status code (when one is set).</summary>
    private static async Task ValidateAsync(SqliteConnection conn, Contact c, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (!HasContent(c))
            throw RegardValidationException.Of("Contact.Error.Empty");
        if (!string.IsNullOrWhiteSpace(c.Kind) && c.Kind != ContactKinds.Person && c.Kind != ContactKinds.Company)
            throw RegardValidationException.Of("Contact.Error.Kind", c.Kind);
        if (Sql.Blank(c.StatusCode) is { } code &&
            await conn.CountAsync("SELECT COUNT(*) FROM status WHERE code=@c", ("c", code)) == 0)
            throw RegardValidationException.Of("Contact.Error.Status", code);
    }

    private static (string, object?)[] Fields(Contact c, string now) => new (string, object?)[]
    {
        ("kind", string.IsNullOrWhiteSpace(c.Kind) ? ContactKinds.Person : c.Kind),
        ("sal", Sql.Blank(c.Salutation)), ("title", Sql.Blank(c.Title)), ("first", Sql.Blank(c.FirstName)),
        ("last", Sql.Blank(c.LastName)), ("company", Sql.Blank(c.Company)), ("job", Sql.Blank(c.JobTitle)),
        ("dept", Sql.Blank(c.Department)), ("status", Sql.Blank(c.StatusCode)), ("ref", Sql.Blank(c.ReferredBy)),
        ("lr", Sql.Blank(c.LastResult)), ("legacy", Sql.Blank(c.LegacyId)), ("now", now),
    };

    internal static async Task WriteChildrenAsync(SqliteConnection conn, long id, Contact c)
    {
        foreach (var p in c.Phones.Where(p => !string.IsNullOrWhiteSpace(p.Number)))
        {
            p.Normalized = TextFold.NormalizePhone(p.Number);
            p.Id = await conn.InsertAsync("INSERT INTO phone(contact_id,kind,number,normalized) VALUES(@c,@k,@n,@nn)",
                ("c", id), ("k", p.Kind), ("n", p.Number.Trim()), ("nn", p.Normalized));
        }
        foreach (var e in c.Emails.Where(e => !string.IsNullOrWhiteSpace(e.Address)))
            e.Id = await conn.InsertAsync("INSERT INTO email(contact_id,kind,address) VALUES(@c,@k,@a)",
                ("c", id), ("k", e.Kind), ("a", e.Address.Trim()));
        foreach (var a in c.Addresses.Where(a => new[] { a.Street, a.Zip, a.City, a.Country }.Any(s => !string.IsNullOrWhiteSpace(s))))
            a.Id = await conn.InsertAsync("INSERT INTO address(contact_id,kind,street,zip,city,country) VALUES(@c,@k,@s,@z,@ci,@co)",
                ("c", id), ("k", a.Kind), ("s", Sql.Blank(a.Street)), ("z", Sql.Blank(a.Zip)), ("ci", Sql.Blank(a.City)), ("co", Sql.Blank(a.Country)));
        foreach (var p in c.ContactPersons.Where(p => !string.IsNullOrWhiteSpace(p.Name)))
            p.Id = await conn.InsertAsync("INSERT INTO contact_person(contact_id,name,job_title,phone,email,note) VALUES(@c,@n,@j,@p,@e,@no)",
                ("c", id), ("n", p.Name.Trim()), ("j", Sql.Blank(p.JobTitle)), ("p", Sql.Blank(p.Phone)), ("e", Sql.Blank(p.Email)), ("no", Sql.Blank(p.Note)));

        foreach (var tag in c.Tags.Select(t => t?.Trim()).Where(t => !string.IsNullOrEmpty(t)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            await conn.ExecAsync("INSERT OR IGNORE INTO tag(name) VALUES(@n)", ("n", tag));
            await using var cmd = conn.Cmd("SELECT id FROM tag WHERE name=@n", ("n", tag));
            var tagId = (long)(await cmd.ExecuteScalarAsync())!;
            await conn.ExecAsync("INSERT OR IGNORE INTO contact_tag(contact_id,tag_id) VALUES(@c,@t)", ("c", id), ("t", tagId));
        }
    }
}
