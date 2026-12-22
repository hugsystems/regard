using Microsoft.Data.Sqlite;
using Regard.Core;
using Regard.Core.Demo;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>demo reset</c>: regenerates the fictional demo data (same as the app's <c>--demo-reset</c>). Only for demo folders.</summary>
internal static class DemoCommands
{
    public static IEnumerable<CliCommand> All()
    {
        yield return new(["demo", "reset"], "Create the demo data again (only with --demo; real data is never touched)",
            "--demo demo reset --yes", ResetAsync, NeedsDatabase: false, Examples: ["--demo demo reset --yes"]);
    }

    private static async Task<int> ResetAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        if (!ctx.Globals.Demo)
            throw new UsageException(Loc.Get("Cli.Demo.DemoResetOnlyWorksIn"));
        var location = DataLocation.Resolve(true, ctx.Env.GetEnv, null, ctx.Globals.DataDir);
        if (!await ctx.ConfirmAsync(Loc.Format("Cli.Demo.TheDemoDataInWill", location.DataDir)))
            return ctx.Emit(new { reset = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));

        SqliteConnection.ClearAllPools();
        DemoDataResult r;
        // The guard refuses the real default folder and folders without both demo marks (database flag AND demo.marker).
        try { r = await DemoGuard.EnsureAsync(location, reset: true, ctx.Time); }
        catch (Exception ex) when (ex is InvalidOperationException or DemoGuardException) { throw new CliFailure(ex.Message); }
        finally { SqliteConnection.ClearAllPools(); }
        return ctx.Emit(new { reset = true, dataDir = location.DataDir, contacts = r.Contacts, historyEntries = r.HistoryEntries, activities = r.Activities },
            () => ctx.Line(Loc.Format("Cli.Demo.DemoDataCreatedAgainIn", location.DataDir, r.Contacts, r.HistoryEntries, r.Activities)));
    }
}
