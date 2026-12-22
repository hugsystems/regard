using Regard.Core;
using Regard.Core.Models;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>history list|add|edit|delete</c>: the history of a contact (newest first).</summary>
internal static class HistoryCommands
{
    public static IEnumerable<CliCommand> All()
    {
        yield return new(["history", "list"], "History of a contact, newest first (filterable by kind)",
            "history list <contact-id> [--type call|meeting|visit|letter|email|note|task|other]", ListAsync, ["type"]);
        yield return new(["history", "add"], "Add a history entry",
            "history add <contact-id> --type T --subject S [--details D] [--date D]", AddAsync, ["type", "subject", "details", "date"],
            Examples: ["history add 12 --type call --subject \"Quote discussed\" --date 2026-03-02T10:15"]);
        yield return new(["history", "edit"], "Change a history entry (entry id from history list)",
            "history edit <entry-id> [--type T] [--subject S] [--details D] [--date D]", EditAsync, ["type", "subject", "details", "date"]);
        yield return new(["history", "delete"], "Delete a history entry (with its attachments)", "history delete <entry-id> --yes", DeleteAsync);
    }

    private static async Task<int> ListAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var c = await ctx.RequireContactAsync(ctx.Id(0, Loc.Get("Cli.Activity.ContactId")));
        var type = ctx.Opt("type") is { } t ? CliContext.Canon(t, HistoryTypes.All, "type") : null;
        var list = await ctx.Svc.History.GetForContactAsync(c.Id, type);
        return ctx.Emit(list, () =>
        {
            if (list.Count == 0) { ctx.Line(Loc.Get("Cli.History.NoHistory")); return; }
            CliOutput.Table(ctx.Out, ["Id", Loc.Get("Cli.History.Date"), Loc.Get("Cli.Activity.Kind"), Loc.Get("Cli.Activity.Subject"), "Details"],
                list.Select(h => new[] { h.Id.ToString(), CliOutput.DateTime(h.OccurredAt), Labels.HistoryType(h.Type), h.Subject, CliOutput.OneLine(h.Details) }));
            ctx.Line();
            ctx.Line(Loc.Format("Cli.Activity.Entries", list.Count));
        });
    }

    private static async Task<int> AddAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var c = await ctx.RequireContactAsync(ctx.Id(0, Loc.Get("Cli.Activity.ContactId")));
        var e = new HistoryEntry
        {
            ContactId = c.Id,
            Type = CliContext.Canon(ctx.Require("type"), HistoryTypes.All, "type"),
            Subject = ctx.Require("subject").Trim(),
            Details = string.IsNullOrWhiteSpace(ctx.Opt("details")) ? null : ctx.Opt("details"),
            OccurredAt = ctx.Opt("date") is { } d ? ctx.ParseDate(d, "date", out _) : ctx.Time.GetLocalNow(),
        };
        var id = await ctx.Svc.History.AddAsync(e);
        return ctx.Emit(new { id, contactId = c.Id }, () => ctx.Line(Loc.Format("Cli.History.HistoryEntryCreatedContact", id, c.Id)));
    }

    private static async Task<int> EditAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var id = ctx.Id(0, Loc.Get("Cli.Attach.EntryId"));
        var e = await ctx.Svc.History.GetAsync(id) ?? throw new CliFailure(Loc.Format("Cli.Attach.HistoryEntryNotFound", id));
        if (!new[] { "type", "subject", "details", "date" }.Any(ctx.Has)) throw new UsageException(Loc.Get("Cli.Activity.NoChangeGivenForExample"));
        if (ctx.Has("type")) e.Type = CliContext.Canon(ctx.Opt("type")!, HistoryTypes.All, "type");
        if (ctx.Has("subject")) e.Subject = ctx.Opt("subject")!.Trim();
        if (ctx.Has("details")) e.Details = string.IsNullOrWhiteSpace(ctx.Opt("details")) ? null : ctx.Opt("details");
        if (ctx.Has("date")) e.OccurredAt = ctx.ParseDate(ctx.Opt("date")!, "date", out _);
        await ctx.Svc.History.UpdateAsync(e);
        return ctx.Emit(new { id, updated = true }, () => ctx.Line(Loc.Format("Cli.History.HistoryEntryChanged", id)));
    }

    private static async Task<int> DeleteAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var id = ctx.Id(0, Loc.Get("Cli.Attach.EntryId"));
        var e = await ctx.Svc.History.GetAsync(id) ?? throw new CliFailure(Loc.Format("Cli.Attach.HistoryEntryNotFound", id));
        if (!await ctx.ConfirmAsync(Loc.Format("Cli.History.DeleteHistoryEntry", id, e.Subject)))
            return ctx.Emit(new { id, deleted = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
        await ctx.Svc.History.DeleteAsync(id);
        return ctx.Emit(new { id, deleted = true }, () => ctx.Line(Loc.Format("Cli.History.HistoryEntryDeleted", id)));
    }
}
