using Regard.Core;
using Regard.Core.Services;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>settings holidays</c>: the state whose public holidays the calendar marks (settings page).</summary>
internal static class SettingsCommands
{
    public static IEnumerable<CliCommand> All()
    {
        yield return new(["settings", "holidays"],
            "Show or set the state for the holidays in the calendar (default BW); --list shows all states",
            "settings holidays [--region BW] [--list]", HolidaysAsync, ["region"], ["list"],
            Examples: ["settings holidays", "settings holidays --region BY", "settings holidays --list"]);
        yield return new(["settings", "language"],
            "Show or set the language of Regard (system, en, de); --lang changes it for one run only",
            "settings language [system|en|de]", LanguageAsync, NeedsDatabase: false,
            Examples: ["settings language", "settings language de"]);
    }

    private static Task<int> LanguageAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var dir = ctx.DataFolder.DataDir;
        var changed = false;
        if (ctx.Args.Positionals.Count == 1) { LanguageSettings.Set(dir, ctx.Args.Positionals[0]); changed = true; }
        var setting = LanguageSettings.Get(dir);
        // the language of this run (--lang, REGARD_LANG) was applied before; report what is in effect now
        var now = Loc.Culture.TwoLetterISOLanguageName;
        return Task.FromResult(ctx.Emit(new { setting, effective = now, changed },
            () => ctx.Line(changed ? Loc.Format("Cli.Settings.LanguageChanged", setting) : Loc.Format("Cli.Settings.Language", setting, now))));
    }

    private static async Task<int> HolidaysAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var holidays = new HolidayService(ctx.Svc.Db);
        if (ctx.Flag("list"))
            return ctx.Emit(HolidayService.Regions.Select(r => new { code = r.Code, name = r.Name }).ToList(), () =>
                CliOutput.Table(ctx.Out, [Loc.Get("Cli.Settings.Code"), Loc.Get("Cli.Settings.State")], HolidayService.Regions.Select(r => new[] { r.Code, r.Name })));

        if (ctx.Opt("region") is { } wanted) await holidays.SetRegionAsync(wanted);
        var region = await holidays.GetRegionAsync();
        var year = ctx.Time.GetLocalNow().Year;
        var days = HolidayService.ForYear(year, region);
        return ctx.Emit(new
        {
            region, name = HolidayService.RegionName(region), year,
            holidays = days.Select(h => new { date = h.Date.ToString("yyyy-MM-dd"), name = h.Name }).ToList(),
        }, () =>
        {
            ctx.Line(Loc.Format("Cli.Settings.HolidaysInTheCalendar", HolidayService.RegionName(region), region));
            ctx.Line();
            CliOutput.Table(ctx.Out, [year.ToString(), Loc.Get("Cli.Settings.Holiday")], days.Select(h => new[] { h.Date.ToString(Loc.Get("Format.DayShort"), Loc.Culture), h.Name }));
        });
    }
}
