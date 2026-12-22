using Regard.Core.Models;
using Regard.Core.Search;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>search saved list|save|run|delete</c>: saved searches (filter combinations that reappear after a restart).</summary>
internal static class SearchCommands
{
    public static IEnumerable<CliCommand> All()
    {
        yield return new(["search", "saved", "list"], "Show saved searches", "search saved list", ListAsync);
        yield return new(["search", "saved", "save"], "Save the current search under a name (the same name overwrites)",
            "search saved save --name N [--text T] [--status A,B] [--where \"zip^=777\"]... [--sort col] [--desc]", SaveAsync,
            ["name", .. QueryOptions.Options], [.. QueryOptions.Flags],
            Examples: ["search saved save --name \"ZIP 777 customers\" --status CUS --where \"zip^=777\""]);
        yield return new(["search", "saved", "run"], "Run a saved search (id or name)", "search saved run <id|name>", RunAsync);
        yield return new(["search", "saved", "delete"], "Delete a saved search", "search saved delete <id|name> --yes", DeleteAsync);
    }

    private static async Task<SavedSearch> FindAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var key = ctx.Positional(0, Loc.Get("Cli.Search.IdOrName"));
        var all = await ctx.Svc.Saved.ListAsync();
        var hit = long.TryParse(key, out var id)
            ? all.FirstOrDefault(s => s.Id == id)
            : all.FirstOrDefault(s => string.Equals(s.Name, key, StringComparison.OrdinalIgnoreCase));
        return hit ?? throw new CliFailure(Loc.Format("Cli.Search.SavedSearchNotFound", key));
    }

    private static async Task<int> ListAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var all = await ctx.Svc.Saved.ListAsync();
        var json = all.Select(s => new { s.Id, s.Name, s.Query });
        return ctx.Emit(json, () =>
        {
            if (all.Count == 0) { ctx.Line(Loc.Get("Cli.Search.NoSavedSearches")); return; }
            CliOutput.Table(ctx.Out, ["Id", "Name", "Filter"], all.Select(s => new[] { s.Id.ToString(), s.Name, QueryOptions.Describe(s.Query) }));
        });
    }

    private static async Task<int> SaveAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var name = ctx.Require("name").Trim();
        var query = await QueryOptions.BuildAsync(ctx);
        var id = await ctx.Svc.Saved.SaveAsync(name, query);
        return ctx.Emit(new { id, name, query }, () => ctx.Line(Loc.Format("Cli.Search.SearchSaved", id, name, QueryOptions.Describe(query))));
    }

    private static async Task<int> RunAsync(CliContext ctx)
    {
        var s = await FindAsync(ctx);
        var rows = await ctx.Svc.Search.SearchAsync(s.Query);
        if (!ctx.Json) ctx.Line(Loc.Format("Cli.Search.Search", s.Name, QueryOptions.Describe(s.Query)));
        return ContactCommands.PrintRows(ctx, rows);
    }

    private static async Task<int> DeleteAsync(CliContext ctx)
    {
        var s = await FindAsync(ctx);
        if (!await ctx.ConfirmAsync(Loc.Format("Cli.Search.DeleteSavedSearch", s.Id, s.Name)))
            return ctx.Emit(new { s.Id, deleted = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
        await ctx.Svc.Saved.DeleteAsync(s.Id);
        return ctx.Emit(new { s.Id, deleted = true }, () => ctx.Line(Loc.Format("Cli.Search.SavedSearchDeleted", s.Id)));
    }
}
