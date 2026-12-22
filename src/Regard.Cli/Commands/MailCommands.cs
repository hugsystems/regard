using System.ComponentModel;
using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Search;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>contact mail</c>: write an email to a contact (opens the default mail program with a <c>mailto:</c> link).</summary>
internal static class MailCommands
{
    public static IEnumerable<CliCommand> All()
    {
        yield return new(["contact", "mail"],
            "Write an email to a contact: opens the default mail program (mailto: link); --print only prints the link, --log adds a history entry",
            "contact mail <id> [--email-index N] [--subject S] [--body B] [--print] [--log]", MailAsync,
            ["email-index", "subject", "body"], ["print", "log"],
            Examples: ["contact mail 12", "contact mail 12 --email-index 2 --subject \"Quote\"", "contact mail 12 --print"]);
    }

    private static async Task<int> MailAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var c = await ctx.RequireContactAsync(ctx.Id(0, Loc.Get("Cli.Activity.ContactId")));
        var addresses = c.Emails.Select(e => e.Address.Trim()).Where(a => a.Length > 0).ToList();
        if (addresses.Count == 0) throw new CliFailure(Loc.Format("Cli.Mail.NoEmail", c.Id));

        var index = 1;
        if (ctx.Opt("email-index") is { } text) index = (int)CliContext.ParseId(text, "--email-index");
        if (index > addresses.Count) throw new CliFailure(Loc.Format("Cli.Mail.NoSuchEmail", c.Id, index, addresses.Count));
        var address = addresses[index - 1];

        var uri = MailtoBuilder.Build(address, ctx.Opt("subject"), ctx.Opt("body"));   // refuses an address with a line break
        var name = ContactSearch.DisplayName(c);

        if (ctx.Flag("print"))
            return ctx.Emit(new { id = c.Id, displayName = name, address, uri },
                () => ctx.Line(uri));

        try { ctx.Env.OpenUri(uri); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            throw new CliFailure(Loc.Format("Cli.Mail.NoMailApp", address));
        }

        long? historyId = null;
        if (ctx.Flag("log"))
            historyId = await ctx.Svc.History.AddAsync(new HistoryEntry
            {
                ContactId = c.Id, Type = HistoryTypes.Email, OccurredAt = ctx.Time.GetLocalNow(),
                Subject = string.IsNullOrWhiteSpace(ctx.Opt("subject")) ? HistoryTexts.EmailWritten : ctx.Opt("subject")!.Trim(),
            });

        return ctx.Emit(new { id = c.Id, displayName = name, address, uri, opened = true, historyId },
            () =>
            {
                ctx.Line(Loc.Format("Cli.Mail.Opened", address, c.Id));
                if (historyId != null) ctx.Line(Loc.Format("Cli.Mail.Logged", historyId));
            });
    }
}
