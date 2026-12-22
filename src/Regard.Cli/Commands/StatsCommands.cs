using Regard.Core.Data;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>stats</c>: counters and the data folder (settings page "Datenordner").</summary>
internal static class StatsCommands
{
    public static IEnumerable<CliCommand> All()
    {
        yield return new(["stats"], "Show counters (contacts, history, appointments, attachments) and the data folder", "stats", RunAsync);
    }

    private static async Task<int> RunAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var s = await ctx.Svc.Stats.GetAsync();
        var loc = ctx.Svc.Location;
        var json = new
        {
            dataDir = loc.DataDir, database = loc.DatabasePath, demo = loc.IsDemo, schemaVersion = RegardDatabase.CurrentSchemaVersion,
            contacts = s.Contacts, deletedContacts = s.DeletedContacts, contactsByStatus = s.ContactsByStatus,
            historyEntries = s.HistoryEntries, historyLast30Days = s.HistoryLast30Days,
            openActivities = s.OpenActivities, overdueActivities = s.OverdueActivities, activitiesToday = s.ActivitiesToday,
            activitiesNext7Days = s.ActivitiesNext7Days, attachments = s.Attachments, attachmentBytes = s.AttachmentBytes,
        };
        var statuses = (await ctx.Svc.Statuses.ListAsync()).ToDictionary(x => x.Code, x => x.DisplayLabel);
        return ctx.Emit(json, () =>
        {
            ctx.Line(Loc.Format("Cli.Stats.DataFolder", loc.DataDir) + (loc.IsDemo ? Loc.Get("Cli.Stats.Demo") : ""));
            ctx.Line(Loc.Format("Cli.Stats.ContactsRecycleBin", s.Contacts, s.DeletedContacts));
            foreach (var st in s.ContactsByStatus)
                ctx.Line($"  {(st.StatusCode != null && statuses.TryGetValue(st.StatusCode, out var shown) ? shown : st.Label ?? st.StatusCode ?? Loc.Get("Cli.Stats.NoStatus")),-18}{st.Count}");
            ctx.Line(Loc.Format("Cli.Stats.HistoryEntriesInTheLast", s.HistoryEntries, s.HistoryLast30Days));
            ctx.Line(Loc.Format("Cli.Stats.OpenAppointmentsOverdueTodayNext", s.OpenActivities, s.OverdueActivities, s.ActivitiesToday, s.ActivitiesNext7Days));
            ctx.Line(Loc.Format("Cli.Stats.Attachments", s.Attachments, CliOutput.Bytes(s.AttachmentBytes)));
        });
    }
}
