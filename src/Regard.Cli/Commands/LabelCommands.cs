using Regard.Core;
using Regard.Core.Models;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary>
/// <c>labels list|add|rename|move|hide|unhide|delete|default</c>: the labels (kinds) of phone numbers, email addresses and addresses
/// (Settings › Labels). A label is addressed by its name (in either language for a built-in one) or by its key.
/// </summary>
internal static class LabelCommands
{
    private const string Lists = "phone|email|address";

    public static IEnumerable<CliCommand> All()
    {
        yield return new(["labels", "list"], "Show the labels of phone numbers, email addresses and addresses (default, hidden, use count)",
            $"labels list [--category {Lists}]", ListAsync, ["category"],
            Examples: ["labels list --category email", "labels list --json"]);
        yield return new(["labels", "add"], "Create a label of your own", $"labels add <{Lists}> <name>", AddAsync,
            Examples: ["labels add phone \"Home office\""]);
        yield return new(["labels", "rename"], "Rename a label (built-in ones too; contacts keep it)", $"labels rename <{Lists}> <label> <new name>", RenameAsync,
            Examples: ["labels rename phone mobile Cell"]);
        yield return new(["labels", "move"], "Move a label to a position of its list (1 = first)", $"labels move <{Lists}> <label> --to N", MoveAsync, ["to"]);
        yield return new(["labels", "hide"], "Hide a label from the pick lists (contacts that have it keep it)", $"labels hide <{Lists}> <label>", HideAsync);
        yield return new(["labels", "unhide"], "Show a hidden label again", $"labels unhide <{Lists}> <label>", UnhideAsync);
        yield return new(["labels", "delete"], "Delete a label of your own that nothing uses (otherwise hide it)", $"labels delete <{Lists}> <label> --yes", DeleteAsync);
        yield return new(["labels", "default"], "Choose the label that new rows start with", $"labels default <{Lists}> <label>", DefaultAsync,
            Examples: ["labels default email private"]);
    }

    internal static string CategoryName(string category) => Loc.Get("Label.Category." + category);

    internal static string CategoryArg(CliContext ctx, int index) =>
        LabelCategories.Parse(ctx.Positional(index, Loc.Get("Cli.Labels.Category")))
        ?? throw new UsageException(Loc.Format("Cli.CliContext.IsNotValidAllowed", "category", ctx.Args.Positionals[index], Lists.Replace('|', ',')));

    private static async Task<LabelEntry> FindAsync(CliContext ctx, string category, int index)
    {
        var text = ctx.Positional(index, Loc.Get("Cli.Labels.Label"));
        var key = await ctx.Svc.Labels.ResolveAsync(category, text) ?? throw new CliFailure(Loc.Format("Label.Error.NotFound", text));
        return (await ctx.Svc.Labels.ListAsync(category)).First(l => l.Key == key);
    }

    private static object Json(LabelUsage u) => new
    {
        category = u.Label.Category, key = u.Label.Key, label = u.Label.Label, builtinKey = u.Label.BuiltinKey, sort = u.Label.Sort,
        hidden = u.Label.Hidden, isDefault = u.Label.IsDefault, inUse = u.UseCount,
    };

    private static async Task<int> ListAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var category = ctx.Opt("category") is { } c
            ? LabelCategories.Parse(c) ?? throw new UsageException(Loc.Format("Cli.CliContext.IsNotValidAllowed", "category", c, Lists.Replace('|', ',')))
            : null;
        var list = await ctx.Svc.Labels.ListWithUsageAsync(category);
        return ctx.Emit(list.Select(Json), () =>
            CliOutput.Table(ctx.Out,
                [Loc.Get("Cli.Labels.Category"), Loc.Get("Cli.Labels.Label"), "Key", Loc.Get("Cli.Labels.Default"), Loc.Get("Cli.Labels.State"), Loc.Get("Cli.Labels.InUse")],
                list.Select(u => new[]
                {
                    CategoryName(u.Label.Category), u.Label.DisplayLabel, u.Label.Key, u.Label.IsDefault ? "*" : "",
                    u.Label.Hidden ? Loc.Get("Cli.Labels.Hidden") : "", u.UseCount.ToString(),
                })));
    }

    private static async Task<int> AddAsync(CliContext ctx)
    {
        var category = CategoryArg(ctx, 0);
        var name = string.Join(' ', ctx.Args.Positionals.Skip(1));
        if (name.Length == 0) throw new UsageException(Loc.Format("Cli.CliContext.IsMissingUsageRegard", Loc.Get("Cli.Labels.Label"), ctx.Command.Usage));
        var label = await ctx.Svc.Labels.AddAsync(category, name);
        return ctx.Emit(new { category, key = label.Key, label = label.Label },
            () => ctx.Line(Loc.Format("Cli.Labels.Added", label.Label, CategoryName(category), label.Key)));
    }

    private static async Task<int> RenameAsync(CliContext ctx)
    {
        var category = CategoryArg(ctx, 0);
        var entry = await FindAsync(ctx, category, 1);
        var name = string.Join(' ', ctx.Args.Positionals.Skip(2));
        if (name.Length == 0) throw new UsageException(Loc.Format("Cli.CliContext.IsMissingUsageRegard", Loc.Get("Cli.Labels.NewName"), ctx.Command.Usage));
        var renamed = await ctx.Svc.Labels.RenameAsync(category, entry.Key, name);
        return ctx.Emit(new { category, key = renamed.Key, label = renamed.Label },
            () => ctx.Line(Loc.Format("Cli.Labels.Renamed", entry.DisplayLabel, renamed.Label)));
    }

    private static async Task<int> MoveAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(2);
        var category = CategoryArg(ctx, 0);
        var entry = await FindAsync(ctx, category, 1);
        var position = (int)CliContext.ParseId(ctx.Require("to"), "--to");
        await ctx.Svc.Labels.MoveAsync(category, entry.Key, position);
        var now = (await ctx.Svc.Labels.ListAsync(category)).FindIndex(l => l.Key == entry.Key) + 1;
        return ctx.Emit(new { category, key = entry.Key, position = now }, () => ctx.Line(Loc.Format("Cli.Labels.Moved", entry.DisplayLabel, now)));
    }

    private static async Task<int> HideAsync(CliContext ctx) => await SetHiddenAsync(ctx, true);
    private static async Task<int> UnhideAsync(CliContext ctx) => await SetHiddenAsync(ctx, false);

    private static async Task<int> SetHiddenAsync(CliContext ctx, bool hidden)
    {
        ctx.NoExtraPositionals(2);
        var category = CategoryArg(ctx, 0);
        var entry = await FindAsync(ctx, category, 1);
        await ctx.Svc.Labels.SetHiddenAsync(category, entry.Key, hidden);
        return ctx.Emit(new { category, key = entry.Key, hidden },
            () => ctx.Line(Loc.Format(hidden ? "Cli.Labels.WasHidden" : "Cli.Labels.WasShown", entry.DisplayLabel)));
    }

    private static async Task<int> DeleteAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(2);
        var category = CategoryArg(ctx, 0);
        var entry = await FindAsync(ctx, category, 1);
        if (!await ctx.ConfirmAsync(Loc.Format("Cli.Labels.DeleteQuestion", entry.DisplayLabel, CategoryName(category))))
            return ctx.Emit(new { category, key = entry.Key, deleted = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
        await ctx.Svc.Labels.DeleteAsync(category, entry.Key);
        return ctx.Emit(new { category, key = entry.Key, deleted = true }, () => ctx.Line(Loc.Format("Cli.Labels.Deleted", entry.DisplayLabel)));
    }

    private static async Task<int> DefaultAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(2);
        var category = CategoryArg(ctx, 0);
        var entry = await FindAsync(ctx, category, 1);
        await ctx.Svc.Labels.SetDefaultAsync(category, entry.Key);
        return ctx.Emit(new { category, key = entry.Key, isDefault = true },
            () => ctx.Line(Loc.Format("Cli.Labels.IsDefault", entry.DisplayLabel, CategoryName(category))));
    }
}
