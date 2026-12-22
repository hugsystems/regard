using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Regard.Core.Data;
using Regard.Core.Models;

namespace Regard.Core.Services;

/// <param name="Path">The folder or zip that was written.</param>
/// <param name="AttachmentFiles">Attachment files that were copied.</param>
/// <param name="MissingAttachments">Attachment rows whose file is gone or invalid (listed in contact.json with <c>missing: true</c>).</param>
public sealed record PersonExportResult(string Path, int AttachmentFiles, int MissingAttachments);

/// <summary>
/// Everything stored about one contact in one package (GDPR Art. 15 access / Art. 20 portability): <c>contact.json</c> with all fields,
/// phones, emails, addresses, contact persons, tags, notes, history and activities, plus the attachment files in <c>attachments\</c>.
/// </summary>
public sealed class PersonExportService
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // readable umlauts
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly RegardDatabase _db;
    private readonly TimeProvider _time;
    private readonly ContactService _contacts;
    private readonly HistoryService _history;
    private readonly NoteService _notes;
    private readonly ActivityService _activities;
    private readonly AttachmentService _attachments;

    public PersonExportService(RegardDatabase db, TimeProvider? time = null)
    {
        _db = db;
        _time = time ?? TimeProvider.System;
        _contacts = new ContactService(db, _time);
        _history = new HistoryService(db, _time);
        _notes = new NoteService(db, _time);
        _activities = new ActivityService(db, _time);
        _attachments = new AttachmentService(db, _time);
    }

    /// <summary>Exports to <paramref name="target"/>: a path ending in <c>.zip</c> creates a zip file, anything else a folder (created; it must be empty or new).</summary>
    public async Task<PersonExportResult> ExportAsync(long contactId, string target, CancellationToken ct = default)
    {
        var path = System.IO.Path.GetFullPath(target);
        var asZip = path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        var dataRoot = System.IO.Path.GetFullPath(_db.DataDir).TrimEnd('\\', '/') + System.IO.Path.DirectorySeparatorChar;
        if ((path + System.IO.Path.DirectorySeparatorChar).StartsWith(dataRoot, StringComparison.OrdinalIgnoreCase))
            throw RegardValidationException.Of("Export.Error.InsideDataFolder", _db.DataDir);
        if (!asZip && Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())
            throw RegardValidationException.Of("Export.Error.NotEmpty");

        var contact = await _contacts.GetAsync(contactId, ct)
            ?? throw RegardValidationException.Missing("Export.Error.NotFound", contactId);

        // build in a staging folder next to the target, then publish by moving/zipping, so a failure never leaves half an export
        var parent = System.IO.Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(parent);
        var staging = System.IO.Path.Combine(parent, ".regard-export-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(staging);
        try
        {
            var result = await BuildAsync(contact, staging, ct);
            if (asZip)
            {
                var tmp = path + ".tmp";
                if (File.Exists(tmp)) File.Delete(tmp);
                ZipFile.CreateFromDirectory(staging, tmp, CompressionLevel.Optimal, includeBaseDirectory: false, Encoding.UTF8);
                File.Move(tmp, path, overwrite: true);
            }
            else
            {
                if (Directory.Exists(path)) Directory.Delete(path);
                Directory.Move(staging, path);
            }
            return result with { Path = path };
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private async Task<PersonExportResult> BuildAsync(Contact c, string folder, CancellationToken ct)
    {
        var history = await _history.GetForContactAsync(c.Id, null, ct);
        var notes = await _notes.GetForContactAsync(c.Id, ct);
        var activities = await _activities.GetForContactAsync(c.Id, ct);

        var copied = 0;
        var missing = 0;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        async Task<object[]> AttachmentsOfAsync(string ownerType, long ownerId)
        {
            var list = new List<object>();
            foreach (var a in await _attachments.ListAsync(ownerType, ownerId, ct))
            {
                var source = AttachmentPaths.TryResolve(_db.AttachmentsDir, a.StoredName);
                string? rel = null;
                if (source != null && File.Exists(source))
                {
                    rel = "attachments/" + a.Id + "_" + SafeFileName(a.FileName);
                    if (used.Add(rel))
                    {
                        Directory.CreateDirectory(System.IO.Path.Combine(folder, "attachments"));
                        File.Copy(source, System.IO.Path.Combine(folder, rel.Replace('/', System.IO.Path.DirectorySeparatorChar)), overwrite: false);
                        copied++;
                    }
                }
                else missing++;
                list.Add(new { a.Id, a.FileName, a.Size, a.Sha256, a.CreatedAt, file = rel, missing = rel == null });
            }
            return list.ToArray();
        }

        var historyJson = new List<object>();
        foreach (var h in history)
            historyJson.Add(new { h.Id, h.Type, h.OccurredAt, h.Subject, h.Details, h.ActivityId, h.CreatedAt, attachments = await AttachmentsOfAsync(OwnerTypes.History, h.Id) });
        var activityJson = new List<object>();
        foreach (var a in activities)
            activityJson.Add(new
            {
                a.Id, a.Type, a.Subject, a.Details, a.Location, a.Start, a.End, a.AllDay, a.Priority, a.DoneAt, a.Result, a.CreatedAt, a.UpdatedAt,
                a.ContactIds, attachments = await AttachmentsOfAsync(OwnerTypes.Activity, a.Id),
            });

        var doc = new
        {
            exportedAt = _time.GetLocalNow(),
            source = "Regard",
            contact = new
            {
                c.Id, c.Kind, c.Salutation, c.Title, c.FirstName, c.LastName, c.Company, c.JobTitle, c.Department, c.StatusCode, c.ReferredBy,
                c.LastResult, c.CreatedAt, c.UpdatedAt, c.DeletedAt, c.LegacyId,
                phones = c.Phones.Select(p => new { p.Id, p.Kind, p.Number }),
                emails = c.Emails.Select(e => new { e.Id, e.Kind, e.Address }),
                addresses = c.Addresses.Select(a => new { a.Id, a.Kind, a.Street, a.Zip, a.City, a.Country }),
                contactPersons = c.ContactPersons.Select(p => new { p.Id, p.Name, p.JobTitle, p.Phone, p.Email, p.Note }),
                tags = c.Tags,
            },
            notes = notes.Select(n => new { n.Id, n.Text, n.CreatedAt, n.UpdatedAt }),
            history = historyJson,
            activities = activityJson,
        };
        await File.WriteAllTextAsync(System.IO.Path.Combine(folder, "contact.json"), JsonSerializer.Serialize(doc, Json), new UTF8Encoding(false), ct);
        return new PersonExportResult(folder, copied, missing);
    }

    private static string SafeFileName(string name)
    {
        var clean = new string(System.IO.Path.GetFileName(name).Select(ch => System.IO.Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch).ToArray()).Trim(' ', '.');
        return clean.Length == 0 ? "datei" : clean.Length > 120 ? clean[^120..] : clean;
    }
}
