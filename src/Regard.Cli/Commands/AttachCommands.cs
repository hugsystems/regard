using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Services;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>attach add|list|open|remove</c>: files are copied into the Regard attachment folder (never linked).</summary>
internal static class AttachCommands
{
    public static IEnumerable<CliCommand> All()
    {
        yield return new(["attach", "add"], "Attach a file to an appointment or history entry (it is copied)",
            "attach add (--activity id | --history id) --file <path>", AddAsync, ["activity", "history", "file"],
            Examples: ["attach add --history 77 --file C:\\Temp\\quote.pdf"]);
        yield return new(["attach", "list"], "Attachments of an appointment, a history entry, or all attachments of a contact",
            "attach list (--activity id | --history id | --contact id)", ListAsync, ["activity", "history", "contact"]);
        yield return new(["attach", "open"],
            "Open an attachment with its associated program (--path-only prints only the path); programs and scripts (.exe, .bat, .ps1 …) only with --yes",
            "attach open <attachment-id> [--path-only] [--yes]", OpenAsync, null, ["path-only"]);
        yield return new(["attach", "reveal"], "Show an attachment in Explorer (file selected, without opening it; --path-only prints only the path)",
            "attach reveal <attachment-id> [--path-only]", RevealAsync, null, ["path-only"]);
        yield return new(["attach", "cleanup"],
            "Find orphaned files in the attachments folder (without --yes only show them) and delete them with --yes; entries without a file are only reported",
            "attach cleanup [--yes]", CleanupAsync);
        yield return new(["attach", "remove"], "Remove an attachment (the file is deleted when nothing else uses it)",
            "attach remove <attachment-id> --yes", RemoveAsync);
    }

    private static (string Type, long Id) Owner(CliContext ctx)
    {
        var hasA = ctx.Has("activity"); var hasH = ctx.Has("history");
        if (hasA == hasH) throw new UsageException(Loc.Get("Cli.Attach.GiveExactlyOneOfActivity"));
        return hasA ? (OwnerTypes.Activity, ctx.OptId("activity", Loc.Get("Cli.Activity.AppointmentId"))!.Value) : (OwnerTypes.History, ctx.OptId("history", Loc.Get("Cli.Attach.EntryId"))!.Value);
    }

    private static object Item(CliContext ctx, Attachment a) => new
    {
        a.Id, a.OwnerType, a.OwnerId, a.FileName, a.Size, a.Sha256, a.CreatedAt, path = ctx.Svc.Attachments.GetFullPath(a),
    };

    private static async Task<int> AddAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var (type, owner) = Owner(ctx);
        var file = Path.GetFullPath(ctx.Require("file"));
        if (!File.Exists(file)) throw new CliFailure(Loc.Format("Cli.Attach.FileNotFound", file));
        if (type == OwnerTypes.Activity && await ctx.Svc.Activities.GetAsync(owner) == null) throw new CliFailure(Loc.Format("Cli.Activity.AppointmentNotFound", owner));
        if (type == OwnerTypes.History && await ctx.Svc.History.GetAsync(owner) == null) throw new CliFailure(Loc.Format("Cli.Attach.HistoryEntryNotFound", owner));
        var a = await ctx.Svc.Attachments.AddAsync(type, owner, file);
        return ctx.Emit(Item(ctx, a), () => ctx.Line(Loc.Format("Cli.Attach.AttachmentCreated", a.Id, a.FileName, CliOutput.Bytes(a.Size))));
    }

    private static async Task<int> ListAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var given = new[] { "activity", "history", "contact" }.Count(ctx.Has);
        if (given != 1) throw new UsageException(Loc.Get("Cli.Attach.GiveExactlyOneOfActivity2"));
        List<Attachment> list;
        if (ctx.Has("contact"))
        {
            var c = await ctx.RequireContactAsync(ctx.OptId("contact", Loc.Get("Cli.Activity.ContactId"))!.Value);
            list = await ctx.Svc.Attachments.ListForContactAsync(c.Id);
        }
        else
        {
            var (type, owner) = Owner(ctx);
            list = await ctx.Svc.Attachments.ListAsync(type, owner);
        }
        return ctx.Emit(list.Select(a => Item(ctx, a)).ToList(), () =>
        {
            if (list.Count == 0) { ctx.Line(Loc.Get("Cli.Attach.NoAttachments")); return; }
            CliOutput.Table(ctx.Out, ["Id", Loc.Get("Cli.Attach.File"), Loc.Get("Cli.Attach.Size"), Loc.Get("Cli.Attach.BelongsTo"), Loc.Get("Cli.Attach.Created")],
                list.Select(a => new[] { a.Id.ToString(), a.FileName, CliOutput.Bytes(a.Size), (a.OwnerType == OwnerTypes.Activity ? Loc.Get("Cli.Attach.Appointment") : Loc.Get("Cli.Attach.History")) + a.OwnerId, CliOutput.Date(a.CreatedAt) }));
        });
    }

    private static async Task<Attachment> RequireAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var id = ctx.Id(0, Loc.Get("Cli.Attach.AttachmentId"));
        return await ctx.Svc.Attachments.GetAsync(id) ?? throw new CliFailure(Loc.Format("Cli.Attach.AttachmentNotFound", id));
    }

    private static async Task<int> OpenAsync(CliContext ctx)
    {
        var a = await RequireAsync(ctx);
        var path = ctx.Svc.Attachments.GetFullPath(a);
        if (!File.Exists(path)) throw new CliFailure(Loc.Format("Cli.Attach.TheStoredFileIsMissing", path));
        if (!ctx.Flag("path-only"))
        {
            // Programs, scripts and shortcuts run code when opened: only with an explicit --yes (or a console answer).
            if (AttachmentService.IsPotentiallyUnsafe(a.FileName) &&
                !await ctx.ConfirmAsync(Loc.Format("Cli.Attach.IsAProgramOrScript", a.FileName, a.Id)))
                return ctx.Emit(new { a.Id, a.FileName, path, opened = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
            ctx.Env.OpenFile(path);
        }
        return ctx.Emit(new { a.Id, a.FileName, path, opened = !ctx.Flag("path-only") },
            () => ctx.Line(ctx.Flag("path-only") ? path : Loc.Format("Cli.Attach.Opened", a.FileName)));
    }

    private static async Task<int> RevealAsync(CliContext ctx)
    {
        var a = await RequireAsync(ctx);
        var path = ctx.Svc.Attachments.GetFullPath(a);
        if (!File.Exists(path)) throw new CliFailure(Loc.Format("Cli.Attach.TheStoredFileIsMissing", path));
        if (!ctx.Flag("path-only")) ctx.Env.RevealFile(path);
        return ctx.Emit(new { a.Id, a.FileName, path, revealed = !ctx.Flag("path-only") },
            () => ctx.Line(ctx.Flag("path-only") ? path : Loc.Format("Cli.Attach.ShownInTheFolder", a.FileName)));
    }

    private static async Task<int> CleanupAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var apply = ctx.Globals.Yes;
        var report = await ctx.Svc.Attachments.CleanupOrphansAsync(dryRun: !apply);
        return ctx.Emit(new
        {
            orphanFiles = report.OrphanFiles, removed = report.RemovedCount, dryRun = !apply,
            missingFiles = report.MissingFiles.Select(m => new { m.Id, m.FileName, m.OwnerType, m.OwnerId }),
        }, () =>
        {
            if (report.OrphanFiles.Count == 0) ctx.Line(Loc.Get("Cli.Attach.NoOrphanedFilesInThe"));
            else if (apply) ctx.Line(Loc.Format("Cli.Attach.OfOrphanedFilesDeleted", report.RemovedCount, report.OrphanFiles.Count));
            else
            {
                ctx.Line(Loc.Format("Cli.Attach.OrphanedFilesWithoutAnEntry", report.OrphanFiles.Count));
                foreach (var f in report.OrphanFiles) ctx.Line("  " + f);
                ctx.Line(Loc.Get("Cli.Attach.ToDeleteRegardAttachCleanup"));
            }
            foreach (var m in report.MissingFiles)
                ctx.Line(Loc.Format("Cli.Attach.FileIsMissingForAttachment", m.Id, m.FileName, (m.OwnerType == OwnerTypes.Activity ? Loc.Get("Cli.Attach.Appointment") : Loc.Get("Cli.Attach.History")), m.OwnerId));
        });
    }

    private static async Task<int> RemoveAsync(CliContext ctx)
    {
        var a = await RequireAsync(ctx);
        if (!await ctx.ConfirmAsync(Loc.Format("Cli.Attach.RemoveAttachment", a.Id, a.FileName)))
            return ctx.Emit(new { a.Id, removed = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
        await ctx.Svc.Attachments.DeleteAsync(a.Id);
        return ctx.Emit(new { a.Id, removed = true }, () => ctx.Line(Loc.Format("Cli.Attach.AttachmentRemoved", a.Id)));
    }
}
