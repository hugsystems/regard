using Regard.Core.Models;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>status list|add|edit|delete</c>: the contact statuses (filter chips and status combo).</summary>
internal static class StatusCommands
{
    public static IEnumerable<CliCommand> All()
    {
        yield return new(["status", "list"], "Show contact statuses (code, name, colour, number of contacts)", "status list", ListAsync);
        yield return new(["status", "add"], "Create a status", "status add --code C --label L [--color #RRGGBB] [--sort N]", AddAsync,
            ["code", "label", "color", "sort"], Examples: ["status add --code MES --label Trade fair contact --color #00838F"]);
        yield return new(["status", "edit"], "Change a status", "status edit <code> [--label L] [--color #RRGGBB] [--sort N]", EditAsync, ["label", "color", "sort"]);
        yield return new(["status", "delete"], "Delete a status (only if no contact uses it)", "status delete <code> --yes", DeleteAsync);
    }

    private static async Task<int> ListAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var list = await ctx.Svc.Statuses.ListAsync();
        var stats = await ctx.Svc.Stats.GetAsync();
        int Count(string code) => stats.ContactsByStatus.FirstOrDefault(s => s.StatusCode == code)?.Count ?? 0;
        return ctx.Emit(list.Select(s => new { s.Code, s.Label, s.Color, s.Sort, builtinKey = s.BuiltinKey, contacts = Count(s.Code) }), () =>
            CliOutput.Table(ctx.Out, ["Code", Loc.Get("Cli.Status.Name"), Loc.Get("Cli.Status.Colour"), Loc.Get("Cli.Status.Order"), Loc.Get("Cli.Activity.Contacts")],
                list.Select(s => new[] { s.Code, s.DisplayLabel, s.Color, s.Sort.ToString(), Count(s.Code).ToString() })));
    }

    // The color format (#RRGGBB) is checked by StatusService.
    private static string Color(string? value) => value ?? "";

    private static int Sort(string value) =>
        int.TryParse(value, out var n) ? n : throw new UsageException(Loc.Get("Cli.Status.SortAWholeNumberIs"));

    private static async Task<int> AddAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var code = ctx.Require("code").Trim().ToUpperInvariant();
        if (await ctx.Svc.Statuses.GetAsync(code) != null) throw new CliFailure(Loc.Format("Cli.Status.StatusAlreadyExistsChangeStatus", code, code));
        var existing = await ctx.Svc.Statuses.ListAsync();
        var s = new Status
        {
            Code = code, Label = ctx.Require("label").Trim(),
            Color = ctx.Has("color") ? Color(ctx.Opt("color")) : "#546E7A",
            Sort = ctx.Has("sort") ? Sort(ctx.Opt("sort")!) : (existing.Count == 0 ? 1 : existing.Max(x => x.Sort) + 1),
        };
        await ctx.Svc.Statuses.SaveAsync(s);
        return ctx.Emit(s, () => ctx.Line(Loc.Format("Cli.Status.StatusCreated", s.Code, s.Label)));
    }

    private static async Task<int> EditAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var code = ctx.Positional(0, Loc.Get("Cli.Status.StatusCode"));
        var s = (await ctx.Svc.Statuses.ListAsync()).FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase))
                ?? throw new CliFailure(Loc.Format("Cli.Status.StatusNotFound", code));
        if (!new[] { "label", "color", "sort" }.Any(ctx.Has)) throw new UsageException(Loc.Get("Cli.Status.NoChangeGivenForExample"));
        if (ctx.Has("label")) s.Label = ctx.Require("label").Trim();
        if (ctx.Has("color")) s.Color = Color(ctx.Opt("color"));
        if (ctx.Has("sort")) s.Sort = Sort(ctx.Opt("sort")!);
        await ctx.Svc.Statuses.SaveAsync(s);
        return ctx.Emit(s, () => ctx.Line(Loc.Format("Cli.Status.StatusChanged", s.Code)));
    }

    private static async Task<int> DeleteAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var code = ctx.Positional(0, Loc.Get("Cli.Status.StatusCode"));
        var s = (await ctx.Svc.Statuses.ListAsync()).FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase))
                ?? throw new CliFailure(Loc.Format("Cli.Status.StatusNotFound", code));
        if (!await ctx.ConfirmAsync(Loc.Format("Cli.Status.DeleteStatus", s.Code, s.Label)))
            return ctx.Emit(new { s.Code, deleted = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
        try { await ctx.Svc.Statuses.DeleteAsync(s.Code); }
        catch (InvalidOperationException) { throw new CliFailure(Loc.Format("Cli.Status.StatusIsStillUsedBy", s.Code)); }
        return ctx.Emit(new { s.Code, deleted = true }, () => ctx.Line(Loc.Format("Cli.Status.StatusDeleted", s.Code)));
    }
}
