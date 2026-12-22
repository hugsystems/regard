using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Quality;
using Regard.Core.Search;
using Regard.Core.Services;
using Regard.Localization;

namespace Regard.Cli.Commands;

/// <summary><c>check</c>, <c>duplicates list</c>, <c>contact merge</c> (data care) and <c>contact export</c> (everything about one person).</summary>
internal static class DataCareCommands
{
    private static Dictionary<QualityIssueKind, string> KindLabels => new()
    {
        [QualityIssueKind.MissingFirstName] = Loc.Get("Cli.DataCare.FirstNameMissing"),
        [QualityIssueKind.MissingLastNameAndCompany] = Loc.Get("Cli.DataCare.NeitherLastNameNorCompany"),
        [QualityIssueKind.MissingPhone] = Loc.Get("Cli.DataCare.PhoneNumberMissing"),
        [QualityIssueKind.MissingEmail] = Loc.Get("Cli.DataCare.EMailMissing"),
        [QualityIssueKind.InvalidEmail] = Loc.Get("Cli.DataCare.EMailInvalid"),
        [QualityIssueKind.InvalidPhone] = Loc.Get("Cli.DataCare.PhoneNumberImplausible"),
        [QualityIssueKind.MissingAddress] = Loc.Get("Cli.DataCare.AddressMissing"),
        [QualityIssueKind.MissingZipOrCity] = Loc.Get("Cli.DataCare.ZIPCodeOrCityMissing"),
        [QualityIssueKind.NoStatus] = Loc.Get("Cli.DataCare.NoStatus"),
        [QualityIssueKind.NoHistoryForYears] = Loc.Format("Cli.DataCare.NoHistoryForYears", DataQualityService.StaleYears),
        [QualityIssueKind.OverdueOpenActivity] = Loc.Get("Cli.DataCare.OverdueOpenAppointment"),
    };

    public static IEnumerable<CliCommand> All()
    {
        yield return new(["check"],
            "Check data quality: score 0–100 (only data quality counts), issues per kind; suggestions (no history for years, overdue appointments) are listed separately. Ignored issues only with --include-ignored",
            "check [--limit N] [--kind kind] [--include-ignored]   (--limit also applies to --json; without --limit, --json returns all issues)", CheckAsync, ["limit", "kind"], ["include-ignored"],
            Examples: ["check", "check --limit 0", "check --kind MissingEmail --json", "check --include-ignored"]);
        yield return new(["check", "ignore"], "Ignore one kind of issue at a contact (no longer counts for the score)",
            "check ignore <contact-id> <kind>", IgnoreAsync, Examples: ["check ignore 12 MissingEmail"]);
        yield return new(["check", "unignore"], "Take back ignoring an issue",
            "check unignore <contact-id> <kind>", UnignoreAsync, Examples: ["check unignore 12 MissingEmail"]);

        yield return new(["duplicates", "list"],
            "List possible duplicates (same company and ZIP code, email, phone number, name and city). Colleagues at the same company, shared mailboxes (info@) and central numbers do not count; ignored groups only with --include-ignored",
            "duplicates list [--include-ignored]", DuplicatesAsync, null, ["include-ignored"], Examples: ["duplicates list --json"]);
        yield return new(["duplicates", "ignore"], "Remember a group of contacts as \"not duplicates\" (it no longer appears in the list)",
            "duplicates ignore <id> <id>...", DuplicatesIgnoreAsync, Examples: ["duplicates ignore 12 40"]);
        yield return new(["duplicates", "unignore"], "Take back ignoring a group",
            "duplicates unignore <id> <id>...", DuplicatesUnignoreAsync, Examples: ["duplicates unignore 12 40"]);

        yield return new(["contact", "merge"],
            "Merge contacts: everything moves to the first contact, the others go to the recycle bin. Without --yes only a preview (exit 3)",
            "contact merge <keep> <id>... [--take field=id]... --yes", MergeAsync, ["take"],
            Examples: ["contact merge 7 9 12 --take company=9 --yes", "contact merge 7 9"]);

        yield return new(["contact", "export"],
            "Write all data of one person (master data, notes, history, appointments, attachments) as a zip or into a folder (right of access / portability)",
            "contact export <id> --out <file.zip|folder>", ExportAsync, ["out"],
            Examples: ["contact export 12 --out C:\\Temp\\auskunft-12.zip"]);
    }

    private static async Task<int> CheckAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        // The table shows 20 issues by default; JSON has no default limit (a script wants all of them) but honours an explicit --limit.
        var limit = ctx.Json ? 0 : 20;
        if (ctx.Opt("limit") is { } l && (!int.TryParse(l, out limit) || limit < 0))
            throw new UsageException(Loc.Get("Cli.DataCare.LimitMustBeANumber"));
        QualityIssueKind? kind = null;
        if (ctx.Opt("kind") is { } k)
        {
            var hit = Enum.GetValues<QualityIssueKind>().Cast<QualityIssueKind?>().FirstOrDefault(v => string.Equals(v.ToString(), k, StringComparison.OrdinalIgnoreCase));
            kind = hit ?? throw new UsageException(Loc.Format("Cli.DataCare.KindIsUnknownAllowed", k, string.Join(", ", Enum.GetNames<QualityIssueKind>())));
        }

        var report = await ctx.Svc.Quality.AnalyzeAsync(ctx.Flag("include-ignored"));
        var issues = (kind == null ? report.Issues : report.Issues.Where(i => i.Kind == kind).ToList())
            .OrderByDescending(i => i.Category == QualityCategory.DataQuality).ThenByDescending(i => i.Weight).ThenBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
        string Group(QualityIssue i) => (i.Category == QualityCategory.DataQuality ? Loc.Get("Cli.DataCare.DataQuality") : Loc.Get("Cli.DataCare.CareHint")) + (i.Ignored ? Loc.Get("Cli.DataCare.Ignored") : "");
        return ctx.Emit(new
        {
            report.ContactCount, report.ContactsWithIssues, report.ContactsWithCareHints, report.Score,
            band = QualityKinds.BandOf(report.Score), report.IgnoredCount, report.CheckedAt,
            counts = report.Counts.ToDictionary(c => CliOutput.CamelCase(c.Key), c => c.Value),
            issueCount = issues.Count, issues = limit == 0 ? issues : issues.Take(limit).ToList(),
        }, () =>
        {
            ctx.Line(Loc.Format("Cli.DataCare.DataQualityOf100Contacts", report.Score, report.ContactCount, report.ContactsWithIssues)
                + Loc.Format("Cli.DataCare.AndWithCareHints", report.ContactsWithCareHints) + (report.IgnoredCount > 0 ? Loc.Format("Cli.DataCare.IgnoredHints", report.IgnoredCount) : ""));
            ctx.Line(Loc.Get("Cli.DataCare.Score100ShareOfDamaged"));
            if (report.ContactCount == 0) return;
            ctx.Line();
            CliOutput.Table(ctx.Out, [Loc.Get("Cli.DataCare.Group"), Loc.Get("Cli.DataCare.Hint"), Loc.Get("Cli.Activity.Kind"), Loc.Get("Cli.DataCare.Count")],
                report.Counts.Where(c => c.Value > 0).OrderByDescending(c => QualityKinds.CategoryOf(c.Key) == QualityCategory.DataQuality).ThenByDescending(c => c.Value)
                    .Select(c => new[] { QualityKinds.CategoryOf(c.Key) == QualityCategory.DataQuality ? Loc.Get("Cli.DataCare.DataQuality") : Loc.Get("Cli.DataCare.CareHint"), KindLabels[c.Key], c.Key.ToString(), c.Value.ToString() }));
            if (issues.Count == 0) return;
            var shown = limit == 0 ? issues : issues.Take(limit).ToList();
            ctx.Line();
            CliOutput.Table(ctx.Out, ["Id", Loc.Get("Cli.DataCare.Contact"), Loc.Get("Cli.DataCare.Group"), Loc.Get("Cli.DataCare.Hint"), Loc.Get("Cli.DataCare.Detail")],
                shown.Select(i => new[] { i.ContactId.ToString(), i.DisplayName, Group(i), KindLabels[i.Kind], i.Detail }));
            if (shown.Count < issues.Count) ctx.Line(Loc.Format("Cli.DataCare.MoreAllCheckLimit0", issues.Count - shown.Count));
        });
    }

    private static QualityIssueKind ParseKind(string text) =>
        Enum.GetValues<QualityIssueKind>().Cast<QualityIssueKind?>().FirstOrDefault(v => string.Equals(v.ToString(), text, StringComparison.OrdinalIgnoreCase))
            ?? throw new UsageException(Loc.Format("Cli.DataCare.KindUnknownAllowed", text, string.Join(", ", Enum.GetNames<QualityIssueKind>())));

    private static async Task<int> IgnoreAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(2);
        var id = ctx.Id(0, Loc.Get("Cli.Activity.ContactId"));
        var kind = ParseKind(ctx.Positional(1, Loc.Get("Cli.Activity.Kind")));
        await ctx.Svc.Quality.IgnoreAsync(id, kind);
        var name = await ctx.ContactNameAsync(id);
        return ctx.Emit(new { contactId = id, kind, ignored = true },
            () => ctx.Line(Loc.Format("Cli.DataCare.HintAtContactIsIgnored", KindLabels[kind], id, name, id, kind)));
    }

    private static async Task<int> UnignoreAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(2);
        var id = ctx.Id(0, Loc.Get("Cli.Activity.ContactId"));
        var kind = ParseKind(ctx.Positional(1, Loc.Get("Cli.Activity.Kind")));
        var was = await ctx.Svc.Quality.UnignoreAsync(id, kind);
        return ctx.Emit(new { contactId = id, kind, ignored = false, changed = was },
            () => ctx.Line(was ? Loc.Format("Cli.DataCare.HintAtContactIsShown", KindLabels[kind], id) : Loc.Get("Cli.DataCare.ThisHintWasNotIgnored")));
    }

    private static async Task<int> DuplicatesAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(0);
        var groups = await ctx.Svc.Quality.FindDuplicatesAsync(ctx.Flag("include-ignored"));
        var names = new Dictionary<long, string>();
        foreach (var id in groups.SelectMany(g => g.ContactIds).Distinct()) names[id] = await ctx.ContactNameAsync(id);
        var named = groups.Select(g => new
        {
            g.Reason, g.Confidence, g.Ignored, contacts = g.ContactIds.Select(id => new { id, displayName = names[id] }).ToList(),
        }).ToList();
        return ctx.Emit(named, () =>
        {
            if (groups.Count == 0) { ctx.Line(Loc.Get("Cli.DataCare.NoPossibleDuplicatesFound")); return; }
            var rows = new List<string[]>();
            for (var i = 0; i < groups.Count; i++)
                rows.Add([(i + 1).ToString(), groups[i].Confidence + " %", groups[i].Reason + (groups[i].Ignored ? Loc.Get("Cli.DataCare.Ignored") : ""),
                    string.Join("; ", groups[i].ContactIds.Select(id => $"{id} {names[id]}"))]);
            CliOutput.Table(ctx.Out, [Loc.Get("Cli.DataCare.No"), Loc.Get("Cli.DataCare.Certainty"), Loc.Get("Cli.DataCare.Reason"), Loc.Get("Cli.Activity.Contacts")], rows);
            ctx.Line();
            ctx.Line(Loc.Format("Cli.DataCare.GroupsMergeRegardContactMerge", groups.Count));
        });
    }

    private static List<long> GroupIds(CliContext ctx)
    {
        if (ctx.Args.Positionals.Count < 2)
            throw new UsageException(Loc.Format("Cli.DataCare.AGroupNeedsAtLeast", ctx.Command.Usage));
        return Enumerable.Range(0, ctx.Args.Positionals.Count).Select(i => ctx.Id(i, Loc.Get("Cli.Activity.ContactId"))).Distinct().ToList();
    }

    private static async Task<int> DuplicatesIgnoreAsync(CliContext ctx)
    {
        var ids = GroupIds(ctx);
        await ctx.Svc.Quality.IgnoreDuplicateGroupAsync(ids);
        return ctx.Emit(new { contactIds = ids, ignored = true },
            () => ctx.Line(Loc.Format("Cli.DataCare.GroupIsNoLongerShown", string.Join(", ", ids), string.Join(' ', ids))));
    }

    private static async Task<int> DuplicatesUnignoreAsync(CliContext ctx)
    {
        var ids = GroupIds(ctx);
        var was = await ctx.Svc.Quality.UnignoreDuplicateGroupAsync(ids);
        return ctx.Emit(new { contactIds = ids, ignored = false, changed = was },
            () => ctx.Line(was ? Loc.Format("Cli.DataCare.GroupIsShownAgain", string.Join(", ", ids)) : Loc.Get("Cli.DataCare.ThisGroupWasNotIgnored")));
    }

    private static async Task<int> MergeAsync(CliContext ctx)
    {
        if (ctx.Args.Positionals.Count < 2)
            throw new UsageException(Loc.Format("Cli.DataCare.TheContactThatStaysAnd", ctx.Command.Usage));
        var keep = ctx.Id(0, Loc.Get("Cli.DataCare.ContactIdKeep"));
        var others = Enumerable.Range(1, ctx.Args.Positionals.Count - 1).Select(i => ctx.Id(i, Loc.Get("Cli.Activity.ContactId"))).ToList();

        var source = new Dictionary<string, long>();
        foreach (var take in ctx.OptAll("take"))
        {
            var eq = take.IndexOf('=');
            if (eq <= 0 || !long.TryParse(take[(eq + 1)..], out var from) || from <= 0)
                throw new UsageException(Loc.Format("Cli.DataCare.TakeExpectsFieldContactId", take, string.Join(", ", MergeFields.All)));
            var field = MergeFields.Canonical(take[..eq])
                ?? throw new UsageException(Loc.Format("Cli.DataCare.TakeFieldIsUnknownFields", take[..eq], string.Join(", ", MergeFields.All)));
            source[field] = from;
        }

        var plan = new MergePlan(keep, others, source);
        var preview = await ctx.Svc.Merge.PreviewAsync(plan);
        var names = new Dictionary<long, string>();
        foreach (var id in new[] { keep }.Concat(others)) names[id] = await ctx.ContactNameAsync(id);

        var shown = preview.Fields.Where(f => f.Values.Values.Any(v => v != null)).ToList();
        void PrintPlan()
        {
            ctx.Line(Loc.Format("Cli.DataCare.MergeContactStays", keep, names[keep]));
            ctx.Line(Loc.Get("Cli.DataCare.GoToTheRecycleBin") + string.Join("; ", others.Select(id => $"{id} ({names[id]})")) + ".");
            ctx.Line(Loc.Get("Cli.DataCare.PhonesEMailsAddressesContact"));
            ctx.Line();
            foreach (var f in shown)
            {
                string Shown(string? value) => value == null ? "–" : "\"" + (f.Name == MergeFields.Kind ? (value == ContactKinds.Company ? Loc.Get("Cli.Contact.Company") : value == ContactKinds.Person ? Labels.ContactKind(value) : value) : value) + "\"";
                var values = string.Join("  |  ", f.Values.Select(v => $"{v.Key}={Shown(v.Value)}{(v.Key == f.SelectedSource ? " *" : "")}"));
                ctx.Line($"  {f.Label,-18}{values}");
            }
            ctx.Line(Loc.Get("Cli.DataCare.ChosenValueChangeWithTake"));
        }

        var previewJson = new
        {
            keep, merge = others, merged = false,
            fields = preview.Fields.Select(f => new { f.Name, f.Label, values = f.Values.ToDictionary(v => v.Key.ToString(), v => v.Value), selectedSource = f.SelectedSource }),
        };

        // Without --yes and without a terminal: show what would happen and stop with 3 (nothing was changed).
        if (!ctx.Globals.Yes && ctx.Env.PromptInput == null)
        {
            if (ctx.Json)
                ctx.WriteJson(new
                {
                    previewJson.keep, previewJson.merge, merged = false, confirmationRequired = true,
                    message = Loc.Get("Cli.DataCare.PreviewNothingWasChangedAdd"), exitCode = CliEntry.ConfirmationRequired, previewJson.fields,
                });
            else
            {
                PrintPlan();
                ctx.Line();
                ctx.Line(Loc.Get("Cli.DataCare.PreviewNothingWasChangedAdd"));
            }
            return CliEntry.ConfirmationRequired;
        }

        if (!ctx.Globals.Yes)
        {
            PrintPlan();
            if (!await ctx.ConfirmAsync(Loc.Get("Cli.DataCare.MergeTheseContactsNow")))
                return ctx.Emit(new { keep, merged = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));
        }

        await ctx.Svc.Merge.MergeAsync(plan);
        return ctx.Emit(new { keep, merge = others, merged = true },
            () => ctx.Line(Loc.Format("Cli.DataCare.ContactSMergedIntoContact", others.Count, keep, names[keep])));
    }

    private static async Task<int> ExportAsync(CliContext ctx)
    {
        ctx.NoExtraPositionals(1);
        var id = ctx.Id(0, Loc.Get("Cli.Activity.ContactId"));
        var target = Path.GetFullPath(ctx.Require("out"));
        var c = await ctx.RequireContactAsync(id);
        if (target.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(target)
            && !await ctx.ConfirmAsync(Loc.Format("Cli.Backup.TheFileExistsAndWill", target)))
            return ctx.Emit(new { id, exported = false }, () => ctx.Line(Loc.Get("Cli.Activity.Cancelled")));

        var result = await new PersonExportService(ctx.Svc.Db, ctx.Time).ExportAsync(id, target);
        var name = ContactSearch.DisplayName(c);
        return ctx.Emit(new { id, path = result.Path, attachmentFiles = result.AttachmentFiles, missingAttachments = result.MissingAttachments, exported = true },
            () => ctx.Line(Loc.Format("Cli.DataCare.DataOfContactWrittenTo", id, name, result.Path, result.AttachmentFiles)
                + (result.MissingAttachments > 0 ? Loc.Format("Cli.DataCare.AttachmentFilesAreMissing", result.MissingAttachments) : "") + ")."));
    }
}
