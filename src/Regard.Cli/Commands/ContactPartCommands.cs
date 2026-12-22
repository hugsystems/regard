using Regard.Core;
using Regard.Core.Models;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>phone|email|address|person add|remove</c>: the repeating parts of a contact.</summary>
internal static class ContactPartCommands
{
    public static IEnumerable<CliCommand> All()
    {
        yield return new(["phone", "add"], "Add a phone number to a contact",
            "phone add <contact-id> --number N [--label L]", PhoneAddAsync, ["number", "label", "kind"],
            Examples: ["phone add 12 --number \"0761 0000-12\" --kind mobile"]);
        yield return new(["phone", "remove"], "Remove a phone number (by --index, --id or --number)",
            "phone remove <contact-id> (--index N | --id N | --number N)", PhoneRemoveAsync, ["index", "id", "number"]);

        yield return new(["email", "add"], "Add an email address to a contact",
            "email add <contact-id> --address A [--label L]", EmailAddAsync, ["address", "label", "kind"]);
        yield return new(["email", "remove"], "Remove an email address (by --index, --id or --address)",
            "email remove <contact-id> (--index N | --id N | --address A)", EmailRemoveAsync, ["index", "id", "address"]);

        yield return new(["address", "add"], "Add an address to a contact",
            "address add <contact-id> [--label L] [--street S] [--zip P] [--city O] [--country L]",
            AddressAddAsync, ["label", "kind", "street", "zip", "city", "country"]);
        yield return new(["address", "remove"], "Remove an address (by --index or --id)",
            "address remove <contact-id> (--index N | --id N)", AddressRemoveAsync, ["index", "id"]);

        yield return new(["person", "add"], "Add another contact person",
            "person add <contact-id> --name N [--job-title T] [--phone P] [--email E] [--note T]", PersonAddAsync,
            ["name", "job-title", "phone", "email", "note"]);
        yield return new(["person", "remove"], "Remove another contact person (by --index, --id or --name)",
            "person remove <contact-id> (--index N | --id N | --name N)", PersonRemoveAsync, ["index", "id", "name"]);
    }

    private static async Task<Contact> LoadAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        return await ctx.RequireContactAsync(ctx.Id(0, Loc.Get("Cli.Activity.ContactId")));
    }

    /// <summary>Finds the list position from --index (1-based, as shown by contact show), --id or the value option.</summary>
    private static int Pick<T>(CliContext ctx, IReadOnlyList<T> list, Func<T, long> id, string valueOption, Func<T, string> value, string what)
    {
        if (ctx.OptId("id", "id") is { } wanted)
        {
            var i = list.ToList().FindIndex(x => id(x) == wanted);
            return i >= 0 ? i : throw new CliFailure(Loc.Format("Cli.ContactPart.WithIdNotFound", what, wanted));
        }
        if (ctx.Opt("index") is { } idx)
        {
            var n = (int)CliContext.ParseId(idx, "--index");
            return n <= list.Count ? n - 1 : throw new CliFailure(Loc.Format("Cli.ContactPart.NoDoesNotExistAvailable", what, n, list.Count));
        }
        if (ctx.Opt(valueOption) is { Length: > 0 } text)
        {
            var i = list.ToList().FindIndex(x => string.Equals(value(x).Trim(), text.Trim(), StringComparison.OrdinalIgnoreCase));
            return i >= 0 ? i : throw new CliFailure(Loc.Format("Cli.ContactPart.NotFound", what, text));
        }
        throw new UsageException(Loc.Format("Cli.ContactPart.GiveIndexIdOrUsage", valueOption, ctx.Command.Usage));
    }

    private static async Task<int> SaveAsync(CliContext ctx, Contact c, string what, string verb, object json)
    {
        await ctx.Svc.Contacts.UpdateAsync(c);
        return ctx.Emit(json, () => ctx.Line(Loc.Format("Cli.ContactPart.Contact", what, verb, c.Id)));
    }

    // ---- phone ----

    private static async Task<int> PhoneAddAsync(CliContext ctx)
    {
        var c = await LoadAsync(ctx);
        var p = new Phone { Number = ctx.Require("number").Trim(), Kind = await ctx.LabelKeyAsync(LabelCategories.Phone, "label", "kind") };
        c.Phones.Add(p);
        await ctx.Svc.Contacts.UpdateAsync(c);
        var labelName = await ctx.LabelNameAsync(LabelCategories.Phone, p.Kind);
        return ctx.Emit(new { contactId = c.Id, phone = p }, () => ctx.Line(Loc.Format("Cli.ContactPart.PhoneNumberAddedContact", p.Number, labelName, c.Id)));
    }

    private static async Task<int> PhoneRemoveAsync(CliContext ctx)
    {
        var c = await LoadAsync(ctx);
        var i = Pick(ctx, c.Phones, p => p.Id, "number", p => p.Number, Loc.Get("Cli.ContactPart.PhoneNumber"));
        var p = c.Phones[i];
        c.Phones.RemoveAt(i);
        return await SaveAsync(ctx, c, Loc.Format("Cli.ContactPart.PhoneNumber2", p.Number), Loc.Get("Cli.Verb.Removed"), new { contactId = c.Id, removed = p });
    }

    // ---- email ----

    private static async Task<int> EmailAddAsync(CliContext ctx)
    {
        var c = await LoadAsync(ctx);
        var e = new Email { Address = ctx.Require("address").Trim(), Kind = await ctx.LabelKeyAsync(LabelCategories.Email, "label", "kind") };
        if (!e.Address.Contains('@')) throw new UsageException(Loc.Format("Cli.ContactPart.AddressIsNotAnE", e.Address));
        c.Emails.Add(e);
        await ctx.Svc.Contacts.UpdateAsync(c);
        var labelName = await ctx.LabelNameAsync(LabelCategories.Email, e.Kind);
        return ctx.Emit(new { contactId = c.Id, email = e }, () => ctx.Line(Loc.Format("Cli.ContactPart.EMailAddedContact", e.Address, labelName, c.Id)));
    }

    private static async Task<int> EmailRemoveAsync(CliContext ctx)
    {
        var c = await LoadAsync(ctx);
        var i = Pick(ctx, c.Emails, e => e.Id, "address", e => e.Address, Loc.Get("Cli.Contact.Email"));
        var e = c.Emails[i];
        c.Emails.RemoveAt(i);
        return await SaveAsync(ctx, c, Loc.Format("Cli.ContactPart.EmailValue", e.Address), Loc.Get("Cli.Verb.Removed"), new { contactId = c.Id, removed = e });
    }

    // ---- address ----

    private static async Task<int> AddressAddAsync(CliContext ctx)
    {
        var c = await LoadAsync(ctx);
        var a = new Address
        {
            Kind = await ctx.LabelKeyAsync(LabelCategories.Address, "label", "kind"),
            Street = Blank(ctx.Opt("street")), Zip = Blank(ctx.Opt("zip")), City = Blank(ctx.Opt("city")), Country = Blank(ctx.Opt("country")),
        };
        if (new[] { a.Street, a.Zip, a.City, a.Country }.All(string.IsNullOrWhiteSpace))
            throw new UsageException(Loc.Get("Cli.ContactPart.GiveAtLeastStreetZip"));
        c.Addresses.Add(a);
        await ctx.Svc.Contacts.UpdateAsync(c);
        var labelName = await ctx.LabelNameAsync(LabelCategories.Address, a.Kind);
        return ctx.Emit(new { contactId = c.Id, address = a }, () => ctx.Line(Loc.Format("Cli.ContactPart.AddressAddedContact", labelName, c.Id)));
    }

    private static async Task<int> AddressRemoveAsync(CliContext ctx)
    {
        var c = await LoadAsync(ctx);
        var i = Pick(ctx, c.Addresses, a => a.Id, "index", _ => "", Loc.Get("Cli.ContactPart.Address"));
        var a = c.Addresses[i];
        c.Addresses.RemoveAt(i);
        return await SaveAsync(ctx, c, Loc.Format("Cli.ContactPart.Address2", a.DisplayKind), Loc.Get("Cli.Verb.Removed"), new { contactId = c.Id, removed = a });
    }

    // ---- contact person ----

    private static async Task<int> PersonAddAsync(CliContext ctx)
    {
        var c = await LoadAsync(ctx);
        var p = new ContactPerson
        {
            Name = ctx.Require("name").Trim(), JobTitle = Blank(ctx.Opt("job-title")), Phone = Blank(ctx.Opt("phone")),
            Email = Blank(ctx.Opt("email")), Note = Blank(ctx.Opt("note")),
        };
        c.ContactPersons.Add(p);
        await ctx.Svc.Contacts.UpdateAsync(c);
        return ctx.Emit(new { contactId = c.Id, person = p }, () => ctx.Line(Loc.Format("Cli.ContactPart.ContactPersonAddedContact", p.Name, c.Id)));
    }

    private static async Task<int> PersonRemoveAsync(CliContext ctx)
    {
        var c = await LoadAsync(ctx);
        var i = Pick(ctx, c.ContactPersons, p => p.Id, "name", p => p.Name, Loc.Get("Cli.ContactPart.ContactPerson"));
        var p = c.ContactPersons[i];
        c.ContactPersons.RemoveAt(i);
        return await SaveAsync(ctx, c, Loc.Format("Cli.ContactPart.ContactPerson2", p.Name), Loc.Get("Cli.Verb.Removed"), new { contactId = c.Id, removed = p });
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
