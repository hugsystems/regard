using Regard.Localization;
namespace Regard.Cli.Commands;

/// <summary><c>tag add|remove|list</c>: keywords (Schlagworte) of a contact.</summary>
internal static class TagCommands
{
    public static IEnumerable<CliCommand> All()
    {
        yield return new(["tag", "list"], "Show all tags with the number of contacts", "tag list", ListAsync);
        yield return new(["tag", "add"], "Add a tag to a contact", "tag add <contact-id> --name T", AddAsync, ["name"],
            Examples: ["tag add 12 --name VIP"]);
        yield return new(["tag", "remove"], "Remove a tag from a contact", "tag remove <contact-id> --name T", RemoveAsync, ["name"]);
    }

    private static async Task<int> ListAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var tags = await ctx.Svc.Contacts.GetTagsAsync();
        return ctx.Emit(tags, () =>
        {
            if (tags.Count == 0) { ctx.Line(Loc.Get("Cli.Tag.NoTags")); return; }
            CliOutput.Table(ctx.Out, [Loc.Get("Cli.Tag.Tag"), Loc.Get("Cli.Activity.Contacts")], tags.Select(t => new[] { t.Name, t.Count.ToString() }));
        });
    }

    private static async Task<int> AddAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var c = await ctx.RequireContactAsync(ctx.Id(0, Loc.Get("Cli.Activity.ContactId")));
        var name = ctx.Require("name").Trim();
        if (c.Tags.Contains(name, StringComparer.OrdinalIgnoreCase))
            return ctx.Emit(new { contactId = c.Id, tag = name, added = false }, () => ctx.Line(Loc.Format("Cli.Tag.ContactAlreadyHasTheTag", c.Id, name)));
        c.Tags.Add(name);
        await ctx.Svc.Contacts.UpdateAsync(c);
        return ctx.Emit(new { contactId = c.Id, tag = name, added = true }, () => ctx.Line(Loc.Format("Cli.Tag.TagAddedContact", name, c.Id)));
    }

    private static async Task<int> RemoveAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var c = await ctx.RequireContactAsync(ctx.Id(0, Loc.Get("Cli.Activity.ContactId")));
        var name = ctx.Require("name").Trim();
        var hit = c.Tags.FirstOrDefault(t => string.Equals(t, name, StringComparison.OrdinalIgnoreCase))
                  ?? throw new CliFailure(Loc.Format("Cli.Tag.ContactDoesNotHaveThe", c.Id, name));
        c.Tags.Remove(hit);
        await ctx.Svc.Contacts.UpdateAsync(c);
        return ctx.Emit(new { contactId = c.Id, tag = hit, removed = true }, () => ctx.Line(Loc.Format("Cli.Tag.TagRemovedContact", hit, c.Id)));
    }
}
