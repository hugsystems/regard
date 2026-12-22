using Regard.Core;
using Regard.Core.Models;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>activity list|show|add|edit|complete|delete</c>: appointments and tasks.</summary>
internal static class ActivityCommands
{
    private static readonly string[] FieldOptions = ["type", "subject", "start", "end", "duration", "location", "priority", "details", "contact"];

    public static IEnumerable<CliCommand> All()
    {
        yield return new(["activity", "list"], "List appointments and tasks (open ones, of a contact, or of a period)",
            "activity list [--contact id] [--from D --to D] [--type meeting|call|task] [--done | --open]",
            ListAsync, ["contact", "from", "to", "type"], ["done", "open"]);
        yield return new(["activity", "show"], "Show an appointment or task with its contacts and attachments", "activity show <id>", ShowAsync);
        yield return new(["activity", "add"], "Create an appointment or task",
            "activity add --subject T [--type meeting|call|task] [--start D] [--end D | --duration minutes] [--all-day (start = first, end = last day)] [--location O] [--priority low|normal|high] [--details T] [--contact id[,id]]",
            AddAsync, FieldOptions, ["all-day"],
            Examples: ["activity add --type call --subject \"Call back quote\" --start 2026-03-02T09:30 --duration 15 --contact 12"]);
        yield return new(["activity", "edit"], "Change an appointment or task (--contact replaces the contact list; an empty value clears a field)",
            "activity edit <id> [options as for add] [--all-day | --timed]", EditAsync, FieldOptions, ["all-day", "timed"]);
        yield return new(["activity", "complete"], "Complete: the result text becomes a history entry (with the same attachments)",
            "activity complete <id> [--result T]", CompleteAsync, ["result"],
            Examples: ["activity complete 40 --result \"Quote accepted\""]);
        yield return new(["activity", "delete"], "Delete an appointment or task (with its attachments)", "activity delete <id> --yes", DeleteAsync);
    }

    internal static string[] Row(Activity a, string contacts) =>
    [
        a.Id.ToString(), CliOutput.When(a.Start, a.AllDay), Labels.ActivityType(a.Type), a.Subject, Labels.Priority(a.Priority),
        a.IsDone ? Loc.Get("Cli.Activity.Done") + CliOutput.Date(a.DoneAt) : Loc.Get("Cli.Activity.Open"), contacts,
    ];

    internal static string[] RowHeaders => ["Id", Loc.Get("Cli.Activity.Start"), Loc.Get("Cli.Activity.Kind"), Loc.Get("Cli.Activity.Subject"), Loc.Get("Cli.Activity.Priority"), Loc.Get("Cli.Activity.State"), Loc.Get("Cli.Activity.Contacts")];

    internal static async Task<int> PrintAsync(CliContext ctx, List<Activity> list, string emptyText)
    {
        if (ctx.Json) { ctx.WriteJson(list); return 0; }
        if (list.Count == 0) { ctx.Line(emptyText); return 0; }
        var rows = new List<string[]>();
        foreach (var a in list) rows.Add(Row(a, await ctx.ContactNamesAsync(a.ContactIds)));
        CliOutput.Table(ctx.Out, RowHeaders, rows);
        ctx.Line();
        ctx.Line(Loc.Format("Cli.Activity.Entries", list.Count));
        return 0;
    }

    private static async Task<int> ListAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        if (ctx.Flag("done") && ctx.Flag("open")) throw new UsageException(Loc.Get("Cli.Activity.DoneAndOpenExcludeEach"));
        List<Activity> list;
        if (ctx.Has("contact"))
            list = await ctx.Svc.Activities.GetForContactAsync(ctx.OptId("contact", Loc.Get("Cli.Activity.ContactId"))!.Value);
        else if (ctx.Has("from") || ctx.Has("to"))
        {
            var (from, to) = TaskCommands.Range(ctx);
            list = await ctx.Svc.Activities.GetRangeAsync(from, to);
        }
        else
            list = await ctx.Svc.Activities.GetTasksAsync(TaskBucket.Open);

        if (ctx.Opt("type") is { } t) { var type = CliContext.Canon(t, ActivityTypes.All, "type"); list = list.Where(a => a.Type == type).ToList(); }
        if (ctx.Flag("done")) list = list.Where(a => a.IsDone).ToList();
        if (ctx.Flag("open")) list = list.Where(a => !a.IsDone).ToList();
        return await PrintAsync(ctx, list, Loc.Get("Cli.Activity.NoAppointmentsFound"));
    }

    private static async Task<int> ShowAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var id = ctx.Id(0, Loc.Get("Cli.Activity.AppointmentId"));
        var a = await ctx.Svc.Activities.GetAsync(id) ?? throw new CliFailure(Loc.Format("Cli.Activity.AppointmentNotFound", id));
        var files = await ctx.Svc.Attachments.ListAsync(OwnerTypes.Activity, id);
        var contactNames = new List<string>();
        foreach (var cid in a.ContactIds) contactNames.Add($"{cid} {await ctx.ContactNameAsync(cid)}");
        return ctx.Emit(new { activity = a, attachments = files }, () =>
        {
            ctx.Line($"{Labels.ActivityType(a.Type)} {a.Id}: {a.Subject}");
            void Field(string label, string? v) { if (!string.IsNullOrWhiteSpace(v)) ctx.Line($"  {label,-12}{v}"); }
            Field(Loc.Get("Cli.Activity.Start"), CliOutput.When(a.Start, a.AllDay) + (a.AllDay ? Loc.Get("Cli.Activity.AllDay") : ""));
            if (a.End != null) Field(Loc.Get("Cli.Activity.End"), CliOutput.When(a.End.Value, a.AllDay));
            Field(Loc.Get("Cli.Activity.Location"), a.Location); Field(Loc.Get("Cli.Activity.Priority"), Labels.Priority(a.Priority)); Field("Details", a.Details);
            Field(Loc.Get("Cli.Activity.Contacts"), string.Join("; ", contactNames));
            Field(Loc.Get("Cli.Activity.State"), a.IsDone ? Loc.Get("Cli.Activity.DoneOn") + CliOutput.DateTime(a.DoneAt) : Loc.Get("Cli.Activity.Open"));
            Field(Loc.Get("Cli.Activity.Result"), a.Result);
            foreach (var f in files) ctx.Line(Loc.Format("Cli.Activity.Attachment", f.Id, f.FileName, CliOutput.Bytes(f.Size)));
        });
    }

    private static void Apply(CliContext ctx, Activity a, bool isEdit)
    {
        static string? V(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        if (ctx.Has("type")) a.Type = CliContext.Canon(ctx.Opt("type")!, ActivityTypes.All, "type");
        if (ctx.Has("subject")) a.Subject = ctx.Opt("subject")!.Trim();
        if (ctx.Has("location")) a.Location = V(ctx.Opt("location"));
        if (ctx.Has("details")) a.Details = V(ctx.Opt("details"));
        if (ctx.Has("priority")) a.Priority = CliContext.Canon(ctx.Opt("priority")!, Priorities.All, "priority");
        if (ctx.Flag("all-day")) a.AllDay = true;
        if (ctx.Flag("timed")) a.AllDay = false;

        var oldStart = a.Start;
        var oldEnd = a.End;
        if (ctx.Has("start"))
        {
            var start = ctx.ParseDate(ctx.Opt("start")!, "start", out _);
            // Keep the length of an existing appointment when only the start moves.
            if (isEdit && a.End != null && !ctx.Has("end") && !ctx.Has("duration")) a.End = start + (a.End.Value - a.Start);
            a.Start = start;
        }
        if (ctx.Has("end"))
            a.End = V(ctx.Opt("end")) is { } e ? ctx.ParseDate(e, "end", out _) : null;
        if (ctx.Has("duration"))
        {
            if (!int.TryParse(ctx.Opt("duration"), out var minutes) || minutes <= 0)
                throw new UsageException(Loc.Get("Cli.Activity.DurationGiveTheMinutesAs"));
            a.End = a.Start.AddMinutes(minutes);
        }

        if (a.AllDay)
        {
            // All-day items: --start is the first day and --end the last day (both included). The stored shape (00:00 of the first day
            // to 00:00 after the last day) is the one Core rule, AllDay.Range.
            var first = AllDay.FirstDay(a.Start);
            DateOnly last;
            if (ctx.Has("end") && a.End is { } endGiven) last = AllDay.FirstDay(endGiven);
            else if (isEdit && !ctx.Has("end") && !ctx.Has("duration") && oldEnd != null)
                last = AllDay.LastDay(oldStart, oldEnd).AddDays(first.DayNumber - AllDay.FirstDay(oldStart).DayNumber); // keep the length
            else last = first;
            (a.Start, a.End) = AllDay.Range(first, last, ctx.Time.LocalTimeZone);
        }
        // Other business rules (subject, end >= start, contacts exist) are checked by ActivityService, not here.
        if (ctx.Has("contact"))
            a.ContactIds = ctx.OptCsv("contact").Select(s => CliContext.ParseId(s, "--contact")).Distinct().ToList();
    }

    private static async Task<int> AddAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var a = new Activity { Type = ActivityTypes.Task, Start = ctx.Time.GetLocalNow() };
        a.Subject = ctx.Require("subject");
        Apply(ctx, a, isEdit: false);
        var id = await ctx.Svc.Activities.CreateAsync(a);
        return ctx.Emit(new { id, type = a.Type, subject = a.Subject, start = a.Start }, () =>
            ctx.Line(Loc.Format("Cli.Activity.Created", Labels.ActivityType(a.Type), id, a.Subject, CliOutput.When(a.Start, a.AllDay))));
    }

    private static async Task<int> EditAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var id = ctx.Id(0, Loc.Get("Cli.Activity.AppointmentId"));
        var a = await ctx.Svc.Activities.GetAsync(id) ?? throw new CliFailure(Loc.Format("Cli.Activity.AppointmentNotFound", id));
        if (!FieldOptions.Any(ctx.Has) && !ctx.Flag("all-day") && !ctx.Flag("timed"))
            throw new UsageException(Loc.Get("Cli.Activity.NoChangeGivenForExample"));
        Apply(ctx, a, isEdit: true);
        await ctx.Svc.Activities.UpdateAsync(a);
        return ctx.Emit(new { id, updated = true }, () => ctx.Line(Loc.Format("Cli.Activity.AppointmentChanged", id)));
    }

    private static async Task<int> CompleteAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var id = ctx.Id(0, Loc.Get("Cli.Activity.AppointmentId"));
        var a = await ctx.Svc.Activities.GetAsync(id) ?? throw new CliFailure(Loc.Format("Cli.Activity.AppointmentNotFound", id));
        if (a.IsDone) throw new CliFailure(Loc.Format("Cli.Activity.AppointmentIsAlreadyDone", id));
        await ctx.Svc.Activities.CompleteAsync(id, ctx.Opt("result"));
        return ctx.Emit(new { id, completed = true, historyEntries = a.ContactIds.Count },
            () => ctx.Line(Loc.Format("Cli.Activity.AppointmentCompletedHistoryEntriesCreated", id, a.ContactIds.Count)));
    }

    private static async Task<int> DeleteAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var id = ctx.Id(0, Loc.Get("Cli.Activity.AppointmentId"));
        var a = await ctx.Svc.Activities.GetAsync(id) ?? throw new CliFailure(Loc.Format("Cli.Activity.AppointmentNotFound", id));
        if (!await ctx.ConfirmAsync(Loc.Format("Cli.Activity.DeletePermanently", Labels.ActivityType(a.Type), id, a.Subject)))
            return ctx.Emit(new { id, deleted = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
        await ctx.Svc.Activities.DeleteAsync(id);
        return ctx.Emit(new { id, deleted = true }, () => ctx.Line(Loc.Format("Cli.Activity.AppointmentDeleted", id)));
    }
}
