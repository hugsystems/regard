using Regard.Core.Models;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>note list|add|edit|delete</c>: notes on a contact (tab "Notizen").</summary>
internal static class NoteCommands
{
    public static IEnumerable<CliCommand> All()
    {
        yield return new(["note", "list"], "Notes of a contact, newest first", "note list <contact-id>", ListAsync);
        yield return new(["note", "add"], "Add a note", "note add <contact-id> --text T", AddAsync, ["text"],
            Examples: ["note add 12 --text \"Call back after the trade fair\""]);
        yield return new(["note", "edit"], "Change a note (note id from note list)", "note edit <note-id> --text T", EditAsync, ["text"]);
        yield return new(["note", "delete"], "Delete a note", "note delete <note-id> --yes", DeleteAsync);
    }

    private static async Task<int> ListAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var c = await ctx.RequireContactAsync(ctx.Id(0, Loc.Get("Cli.Activity.ContactId")));
        var notes = await ctx.Svc.Notes.GetForContactAsync(c.Id);
        return ctx.Emit(notes, () =>
        {
            if (notes.Count == 0) { ctx.Line(Loc.Get("Cli.Note.NoNotes")); return; }
            foreach (var n in notes)
            {
                ctx.Line($"[{n.Id}] {CliOutput.DateTime(n.CreatedAt)}" + (n.UpdatedAt > n.CreatedAt ? Loc.Format("Cli.Note.Changed", CliOutput.DateTime(n.UpdatedAt)) : ""));
                foreach (var line in n.Text.Replace("\r", "").Split('\n')) ctx.Line("    " + line);
            }
        });
    }

    private static async Task<int> AddAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var c = await ctx.RequireContactAsync(ctx.Id(0, Loc.Get("Cli.Activity.ContactId")));
        var text = ctx.Require("text");
        var id = await ctx.Svc.Notes.AddAsync(c.Id, text);
        return ctx.Emit(new { id, contactId = c.Id }, () => ctx.Line(Loc.Format("Cli.Note.NoteCreatedContact", id, c.Id)));
    }

    private static async Task<Note> FindAsync(CliContext ctx, long noteId) =>
        await ctx.Svc.Notes.GetAsync(noteId) ?? throw new CliFailure(Loc.Format("Cli.Note.NoteNotFound", noteId));

    private static async Task<int> EditAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var id = ctx.Id(0, Loc.Get("Cli.Note.NoteId"));
        var text = ctx.Require("text");
        await FindAsync(ctx, id);
        await ctx.Svc.Notes.UpdateAsync(id, text);
        return ctx.Emit(new { id, updated = true }, () => ctx.Line(Loc.Format("Cli.Note.NoteChanged", id)));
    }

    private static async Task<int> DeleteAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var id = ctx.Id(0, Loc.Get("Cli.Note.NoteId"));
        var n = await FindAsync(ctx, id);
        if (!await ctx.ConfirmAsync(Loc.Format("Cli.Note.DeleteNote", id)))
            return ctx.Emit(new { id, deleted = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
        await ctx.Svc.Notes.DeleteAsync(n.Id);
        return ctx.Emit(new { id, deleted = true }, () => ctx.Line(Loc.Format("Cli.Note.NoteDeleted", id)));
    }
}
