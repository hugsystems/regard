using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Search;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>contact list|search|show|add|edit|delete|restore|deleted</c>: the contact list, the editor and the recycle bin.</summary>
internal static class ContactCommands
{
    private static readonly string[] FieldOptions =
    [
        "kind", "salutation", "title", "first-name", "last-name", "company", "job-title", "department", "status",
        "referred-by", "last-result",
        // first address (edit changes the first address, add creates it)
        "address-kind", "address-label", "street", "zip", "city", "country",
    ];

    private static readonly string[] AddOnlyOptions = ["phone", "phone-kind", "phone-label", "email", "email-kind", "email-label", "tag"];

    public static IEnumerable<CliCommand> All()
    {
        yield return new(["contact", "list"], "List contacts (filter and sort)",
            "contact list [--text T] [--status A,B] [--where \"zip^=777\"]... [--sort col] [--desc]",
            ListAsync, [.. QueryOptions.Options], [.. QueryOptions.Flags],
            Examples: ["contact list --status CUS --where \"zip^=777\" --sort city", "--demo contact list --json"]);

        yield return new(["contact", "search"], "Quick search across all fields (name, company, city, ZIP, phone, email, notes, tags)",
            "contact search <text> | --text T [more filters as for contact list]",
            ListAsync, [.. QueryOptions.Options], [.. QueryOptions.Flags],
            Examples: ["contact search kessler", "--demo contact search --text kessler --json"]);

        yield return new(["contact", "show"], "Show one contact with all fields", "contact show <id>", ShowAsync,
            Examples: ["contact show 12"]);

        yield return new(["contact", "add"], "Create a contact (one filled field is enough)",
            "contact add [--last-name N] [--first-name V] [--company F] [--status CODE] [--phone N [--phone-label L]] [--email A [--email-label L]] [--street S --zip P --city O] [--tag T]... [--if-not-exists]",
            AddAsync, [.. FieldOptions, .. AddOnlyOptions], ["if-not-exists"],
            Examples: ["contact add --company \"Sample Ltd\" --city Berlin --zip 10115 --status PRO",
                "contact add --company \"Sample Ltd\" --zip 10115 --if-not-exists   (creates nothing if company + ZIP or name + email exist already)"]);

        yield return new(["contact", "edit"], "Change contact fields (an empty value clears the field); writes a \"Contact changed\" history entry",
            "contact edit <id> [field options as for add]", EditAsync, [.. FieldOptions],
            Examples: ["contact edit 12 --status CUS --city Berlin"]);

        yield return new(["contact", "delete"], "Move a contact to the recycle bin (can be restored)", "contact delete <id> --yes",
            DeleteAsync, Examples: ["contact delete 12 --yes"]);

        yield return new(["contact", "restore"], "Restore a contact from the recycle bin", "contact restore <id>", RestoreAsync);

        yield return new(["contact", "deleted"], "Show the recycle bin", "contact deleted", DeletedAsync);

        yield return new(["contact", "purge"],
            "Delete a contact permanently (only from the recycle bin) with its history, notes, appointments and attachments; --all empties the recycle bin",
            "contact purge <id> --yes | contact purge --all --yes", PurgeAsync, Flags: ["all"],
            Examples: ["contact purge 12 --yes", "contact purge --all --yes"]);
    }

    internal static string[] Row(ContactListRow r) =>
    [
        r.Id.ToString(), CliOutput.Text(r.Company), r.DisplayName, CliOutput.Text(r.Zip), CliOutput.Text(r.City),
        CliOutput.Text(r.StatusLabel ?? r.StatusCode), CliOutput.Text(r.MainPhone), CliOutput.Date(r.LastReached),
    ];

    /// <summary>The row for JSON: like the table, but the status label is the stored one (JSON does not change with the language).</summary>
    internal static System.Text.Json.Nodes.JsonObject JsonRow(ContactListRow r)
    {
        var node = System.Text.Json.JsonSerializer.SerializeToNode(r, CliOutput.JsonOptions)!.AsObject();
        node["statusLabel"] = r.StatusStoredLabel;
        node.Remove("statusStoredLabel");
        return node;
    }

    internal static int PrintRows(CliContext ctx, List<ContactListRow> rows, string? description = null)
    {
        return ctx.Emit(rows.Select(JsonRow).ToList(), () =>
        {
            if (rows.Count == 0) { ctx.Line(Loc.Get("Cli.Contact.NoContactsFound")); return; }
            CliOutput.Table(ctx.Out, ["Id", Loc.Get("Cli.Contact.Company"), "Name", Loc.Get("Cli.Contact.ZIP"), Loc.Get("Cli.Activity.City"), "Status", Loc.Get("Cli.Contact.Phone"), Loc.Get("Cli.Contact.Reached")], rows.Select(Row));
            ctx.Line();
            ctx.Line(Loc.Format("Cli.Contact.Contacts", rows.Count) + (description != null ? " (" + description + ")" : ""));
        });
    }

    private static async Task<int> ListAsync(CliContext ctx)
    {
        var positional = ctx.Command.Words[^1] == "search" && ctx.Args.Positionals.Count > 0 ? string.Join(' ', ctx.Args.Positionals) : null;
        if (ctx.Command.Words[^1] == "list") ctx.NoExtraPositionals(0);
        var query = await QueryOptions.BuildAsync(ctx, positional);
        var rows = await ctx.Svc.Search.SearchAsync(query);
        return PrintRows(ctx, rows, QueryOptions.Describe(query));
    }

    private static async Task<int> ShowAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var c = await ctx.RequireContactAsync(ctx.Id(0, Loc.Get("Cli.Activity.ContactId")));
        var status = c.StatusCode == null ? null : await ctx.Svc.Statuses.GetAsync(c.StatusCode);
        // the same fields as "contact list": displayName and statusLabel next to the contact's own fields
        var json = System.Text.Json.JsonSerializer.SerializeToNode(c, CliOutput.JsonOptions)!.AsObject();
        json["displayName"] = ContactSearch.DisplayName(c);
        json["statusLabel"] = status?.Label;
        return ctx.Emit(json, () =>
        {
            var name = ContactSearch.DisplayName(c);
            ctx.Line(Loc.Format("Cli.Contact.Contact", c.Id, name) + (c.DeletedAt != null ? Loc.Get("Cli.Contact.InTheRecycleBinSince") + CliOutput.DateTime(c.DeletedAt) + "]" : ""));
            void Field(string label, string? value) { if (!string.IsNullOrWhiteSpace(value)) ctx.Line($"  {label,-14}{value}"); }
            Field(Loc.Get("Cli.Activity.Kind"), Labels.ContactKind(c.Kind));
            Field(Loc.Get("Cli.Contact.Salutation"), Labels.Salutation(c.Salutation)); Field(Loc.Get("Cli.Contact.Title"), c.Title); Field(Loc.Get("Cli.Contact.FirstName"), c.FirstName); Field(Loc.Get("Cli.Contact.LastName"), c.LastName);
            Field(Loc.Get("Cli.Contact.Company"), c.Company); Field("Position", c.JobTitle); Field(Loc.Get("Cli.Contact.Department"), c.Department);
            Field("Status", status == null ? c.StatusCode : $"{status.Code} {status.Label}");
            Field(Loc.Get("Cli.Contact.ReferredBy"), c.ReferredBy); Field(Loc.Get("Cli.Contact.LastResult"), c.LastResult);
            Field(Loc.Get("Cli.Contact.Tags"), string.Join(", ", c.Tags));
            Section(Loc.Get("Cli.Contact.Phone"), c.Phones.Select((p, i) => $"{i + 1}) {p.DisplayKind,-9} {p.Number}   (id {p.Id})"));
            Section(Loc.Get("Cli.Contact.Email"), c.Emails.Select((e, i) => $"{i + 1}) {e.DisplayKind,-9} {e.Address}   (id {e.Id})"));
            Section(Loc.Get("Cli.Contact.Addresses"), c.Addresses.Select((a, i) =>
                $"{i + 1}) {a.DisplayKind,-9} {string.Join(", ", new[] { a.Street, $"{a.Zip} {a.City}".Trim(), Labels.Country(a.Country) }.Where(s => !string.IsNullOrWhiteSpace(s)))}   (id {a.Id})"));
            Section(Loc.Get("Cli.Contact.ContactPersons"), c.ContactPersons.Select((p, i) =>
                $"{i + 1}) {p.Name}" + (string.IsNullOrWhiteSpace(p.JobTitle) ? "" : $", {p.JobTitle}")
                + (string.IsNullOrWhiteSpace(p.Phone) ? "" : $", {p.Phone}") + (string.IsNullOrWhiteSpace(p.Email) ? "" : $", {p.Email}") + $"   (id {p.Id})"));
            ctx.Line(Loc.Format("Cli.Contact.Changed", Loc.Get("Cli.Attach.Created"), CliOutput.DateTime(c.CreatedAt), CliOutput.DateTime(c.UpdatedAt)));

            void Section(string title, IEnumerable<string> lines)
            {
                var list = lines.ToList();
                if (list.Count == 0) return;
                ctx.Line($"  {title}:");
                foreach (var l in list) ctx.Line("    " + l);
            }
        });
    }

    private static async Task<int> AddAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var c = new Contact();
        await ApplyFieldsAsync(ctx, c, isEdit: false);
        if (!ctx.Has("kind")) c.Kind = string.IsNullOrWhiteSpace(c.LastName) && !string.IsNullOrWhiteSpace(c.Company) ? ContactKinds.Company : ContactKinds.Person;

        // a row without a label takes the default of its list (labels default ...)
        if (ctx.Opt("phone") is { Length: > 0 } phone)
            c.Phones.Add(new Phone { Number = phone, Kind = await ctx.LabelKeyAsync(LabelCategories.Phone, "phone-label", "phone-kind") });
        if (ctx.Opt("email") is { Length: > 0 } email)
            c.Emails.Add(new Email { Address = email, Kind = await ctx.LabelKeyAsync(LabelCategories.Email, "email-label", "email-kind") });
        c.Tags.AddRange(ctx.OptCsv("tag"));

        if (ctx.Flag("if-not-exists") && await ctx.Svc.Quality.FindExistingAsync(c) is { } existingId)
        {
            var existing = await ctx.RequireContactAsync(existingId);
            var existingName = ContactSearch.DisplayName(existing);
            return ctx.Emit(new { id = existingId, displayName = existingName, created = false },
                () => ctx.Line(Loc.Format("Cli.Contact.ContactAlreadyExistsNothingCreated", existingId, existingName)));
        }

        var id = await ctx.Svc.Contacts.CreateAsync(c);
        return ctx.Emit(new { id, displayName = ContactSearch.DisplayName(c), created = true },
            () => ctx.Line(Loc.Format("Cli.Contact.ContactCreated", id, ContactSearch.DisplayName(c))));
    }

    private static async Task<int> EditAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var c = await ctx.RequireContactAsync(ctx.Id(0, Loc.Get("Cli.Activity.ContactId")));
        if (!FieldOptions.Any(ctx.Has)) throw new UsageException(Loc.Get("Cli.Contact.NoChangeGivenForExample"));
        await ApplyFieldsAsync(ctx, c, isEdit: true);
        await ctx.Svc.Contacts.UpdateAsync(c); // ContactService validates name and status
        return ctx.Emit(new { id = c.Id, updated = true }, () => ctx.Line(Loc.Format("Cli.Contact.ContactChanged", c.Id)));
    }

    private static async Task ApplyFieldsAsync(CliContext ctx, Contact c, bool isEdit)
    {
        static string? V(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        if (ctx.Has("kind"))
        {
            var k = ctx.Opt("kind")!.ToLowerInvariant();
            c.Kind = k switch
            {
                "person" => ContactKinds.Person, "company" or "firma" => ContactKinds.Company,
                _ => throw new UsageException(Loc.Get("Cli.Contact.KindAllowedArePersonAnd")),
            };
        }
        if (ctx.Has("salutation")) c.Salutation = V(ctx.Opt("salutation"));
        if (ctx.Has("title")) c.Title = V(ctx.Opt("title"));
        if (ctx.Has("first-name")) c.FirstName = V(ctx.Opt("first-name"));
        if (ctx.Has("last-name")) c.LastName = V(ctx.Opt("last-name"));
        if (ctx.Has("company")) c.Company = V(ctx.Opt("company"));
        if (ctx.Has("job-title")) c.JobTitle = V(ctx.Opt("job-title"));
        if (ctx.Has("department")) c.Department = V(ctx.Opt("department"));
        if (ctx.Has("referred-by")) c.ReferredBy = V(ctx.Opt("referred-by"));
        if (ctx.Has("last-result")) c.LastResult = V(ctx.Opt("last-result"));

        if (ctx.Has("status"))
        {
            var code = V(ctx.Opt("status"));
            if (code != null)
            {
                // Only the spelling is normalized here ("pro" -> "PRO"); whether the status exists is decided by ContactService.
                var known = await ctx.Svc.Statuses.ListAsync();
                code = known.FirstOrDefault(s => string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase))?.Code ?? code;
            }
            c.StatusCode = code;
        }

        var addressOptions = new[] { "address-kind", "street", "zip", "city", "country" };
        if (addressOptions.Any(ctx.Has))
        {
            var a = c.Addresses.FirstOrDefault();
            if (a == null) c.Addresses.Add(a = new Address { Kind = await ctx.LabelKeyAsync(LabelCategories.Address) });
            if (ctx.Has("address-label") || ctx.Has("address-kind")) a.Kind = await ctx.LabelKeyAsync(LabelCategories.Address, "address-label", "address-kind");
            if (ctx.Has("street")) a.Street = V(ctx.Opt("street"));
            if (ctx.Has("zip")) a.Zip = V(ctx.Opt("zip"));
            if (ctx.Has("city")) a.City = V(ctx.Opt("city"));
            if (ctx.Has("country")) a.Country = V(ctx.Opt("country"));
        }
    }

    private static async Task<int> DeleteAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var id = ctx.Id(0, Loc.Get("Cli.Activity.ContactId"));
        var c = await ctx.RequireContactAsync(id);
        var name = ContactSearch.DisplayName(c);
        if (c.DeletedAt != null) // repeated delete: the wanted state is reached, nothing to confirm
            return ctx.Emit(new { id, deleted = false, alreadyDeleted = true },
                () => ctx.Line(Loc.Format("Cli.Contact.ContactIsAlreadyInThe", id, name)));
        if (!await ctx.ConfirmAsync(Loc.Format("Cli.Contact.MoveContactToTheRecycle", id, name)))
            return ctx.Emit(new { id, deleted = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
        await ctx.Svc.Contacts.DeleteAsync(id);
        return ctx.Emit(new { id, deleted = true, alreadyDeleted = false }, () => ctx.Line(Loc.Format("Cli.Contact.ContactIsInTheRecycle", id, name, id)));
    }

    private static async Task<int> RestoreAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var id = ctx.Id(0, Loc.Get("Cli.Activity.ContactId"));
        var c = await ctx.RequireContactAsync(id);
        if (c.DeletedAt == null) throw new CliFailure(Loc.Format("Cli.Contact.ContactIsNotInThe", id));
        await ctx.Svc.Contacts.RestoreAsync(id);
        return ctx.Emit(new { id, restored = true }, () => ctx.Line(Loc.Format("Cli.Contact.ContactRestored", id)));
    }

    private static async Task<int> PurgeAsync(CliContext ctx)
    {
        if (ctx.Flag("all"))
        {
            ctx.NoExtraPositionals(0);
            var bin = await ctx.Svc.Contacts.ListDeletedAsync();
            if (bin.Count == 0) return ctx.Emit(new { purged = 0 }, () => ctx.Line(Loc.Get("Cli.Contact.TheRecycleBinIsEmpty")));
            if (!await ctx.ConfirmAsync(Loc.Format("Cli.Contact.EmptyTheRecycleBinContacts", bin.Count)))
                return ctx.Emit(new { purged = 0 }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
            var count = await ctx.Svc.Contacts.PurgeAllDeletedAsync();
            return ctx.Emit(new { purged = count }, () => ctx.Line(Loc.Format("Cli.Contact.ContactsDeletedPermanently", count)));
        }

        ctx.NoExtraPositionals(1);
        var id = ctx.Id(0, Loc.Get("Cli.Activity.ContactId"));
        var c = await ctx.RequireContactAsync(id);
        var name = ContactSearch.DisplayName(c);
        if (c.DeletedAt == null)
            throw new CliFailure(Loc.Format("Cli.Contact.ContactIsNotInThe2", id, name, id));
        if (!await ctx.ConfirmAsync(Loc.Format("Cli.Contact.PermanentlyDeleteContactWithIts", id, name)))
            return ctx.Emit(new { id, purged = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
        await ctx.Svc.Contacts.PurgeAsync(id);
        return ctx.Emit(new { id, purged = true }, () => ctx.Line(Loc.Format("Cli.Contact.ContactDeletedPermanently", id, name)));
    }

    private static async Task<int> DeletedAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var rows = await ctx.Svc.Contacts.ListDeletedAsync();
        return ctx.Emit(rows.Select(JsonRow).ToList(), () =>
        {
            if (rows.Count == 0) { ctx.Line(Loc.Get("Cli.Contact.TheRecycleBinIsEmpty")); return; }
            CliOutput.Table(ctx.Out, ["Id", Loc.Get("Cli.Contact.Company"), "Name", Loc.Get("Cli.Contact.ZIP"), Loc.Get("Cli.Activity.City"), "Status", Loc.Get("Cli.Contact.Phone"), Loc.Get("Cli.Contact.Reached")], rows.Select(Row));
            ctx.Line();
            ctx.Line(Loc.Format("Cli.Contact.ContactsInTheRecycleBin", rows.Count));
        });
    }
}
