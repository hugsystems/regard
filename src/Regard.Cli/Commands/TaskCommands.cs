using Regard.Core.Models;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>tasks</c> (task list by bucket) and <c>calendar --from --to</c> (day/week/month range).</summary>
internal static class TaskCommands
{
    public static IEnumerable<CliCommand> All()
    {
        yield return new(["tasks"], "Task list: overdue, today, next 7 days (or one range with --bucket)",
            "tasks [--bucket overdue|today|week|later|open]", TasksAsync, ["bucket"],
            Examples: ["tasks", "tasks --bucket overdue --json"]);
        yield return new(["calendar"], "Calendar: appointments of a period (default: today to 7 days ahead)",
            "calendar [--from D] [--to D]", CalendarAsync, ["from", "to"],
            Examples: ["calendar --from 2026-03-02 --to 2026-03-08"]);
    }

    /// <summary>[from, to): a date-only <c>--to</c> includes that whole day. Defaults: today, today + 7 days.</summary>
    internal static (DateTimeOffset From, DateTimeOffset To) Range(CliContext ctx)
    {
        var today = ctx.ParseDate("today", "from", out _);
        var from = ctx.Has("from") ? ctx.ParseDate(ctx.Opt("from")!, "from", out _) : today;
        DateTimeOffset to;
        if (ctx.Has("to"))
        {
            to = ctx.ParseDate(ctx.Opt("to")!, "to", out var hasTime);
            if (!hasTime) to = to.AddDays(1);
        }
        else to = from.AddDays(7);
        if (to <= from) throw new UsageException(Loc.Get("Cli.Task.ToMustBeAfterFrom"));
        return (from, to);
    }

    private static (string Key, string Title, TaskBucket Bucket)[] Sections =>
    [
        ("overdue", Loc.Get("Cli.Task.Overdue"), TaskBucket.Overdue),
        ("today", Loc.Get("Cli.Task.Today"), TaskBucket.Today),
        ("week", Loc.Get("Cli.Task.Next7Days"), TaskBucket.Next7Days),
    ];

    private static async Task<int> TasksAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        if (ctx.Opt("bucket") is { } b)
        {
            var (key, title, bucket) = b.ToLowerInvariant() switch
            {
                "overdue" => ("overdue", Loc.Get("Cli.Task.Overdue"), TaskBucket.Overdue),
                "today" => ("today", Loc.Get("Cli.Task.Today"), TaskBucket.Today),
                "week" or "next7days" => ("week", Loc.Get("Cli.Task.Next7Days"), TaskBucket.Next7Days),
                "later" => ("later", Loc.Get("Cli.Task.Later"), TaskBucket.Later),
                "open" => ("open", Loc.Get("Cli.Task.AllOpen"), TaskBucket.Open),
                _ => throw new UsageException(Loc.Format("Cli.Task.BucketIsUnknownAllowedOverdue", b)),
            };
            var list = await ctx.Svc.Activities.GetTasksAsync(bucket);
            if (ctx.Json) { ctx.WriteJson(list); return 0; }
            ctx.Line($"{title}:");
            return await ActivityCommands.PrintAsync(ctx, list, Loc.Get("Cli.Task.NothingOpen"));
        }

        var all = new Dictionary<string, List<Activity>>();
        foreach (var (key, _, bucket) in Sections) all[key] = await ctx.Svc.Activities.GetTasksAsync(bucket);
        if (ctx.Json) { ctx.WriteJson(all); return 0; }
        foreach (var (key, title, _) in Sections)
        {
            ctx.Line($"{title} ({all[key].Count}):");
            await ActivityCommands.PrintAsync(ctx, all[key], "  –");
            ctx.Line();
        }
        return 0;
    }

    private static async Task<int> CalendarAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var (from, to) = Range(ctx);
        var list = await ctx.Svc.Activities.GetRangeAsync(from, to);
        if (!ctx.Json) ctx.Line(Loc.Format("Cli.Task.Calendar", CliOutput.Date(from), CliOutput.Date(to.AddTicks(-1))));
        return await ActivityCommands.PrintAsync(ctx, list, Loc.Get("Cli.Task.NoAppointmentsInThePeriod"));
    }
}
