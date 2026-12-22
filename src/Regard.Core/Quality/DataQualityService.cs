using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Regard.Core.Data;
using Regard.Core.Models;
using Regard.Core.Search;
using Regard.Localization;

namespace Regard.Core.Quality;

public enum QualityIssueKind
{
    MissingFirstName, MissingLastNameAndCompany, MissingPhone, MissingEmail, InvalidEmail,
    InvalidPhone, MissingAddress, MissingZipOrCity, NoStatus, NoHistoryForYears, OverdueOpenActivity,
}

/// <summary>
/// <b>Datenqualität</b>: missing or invalid values; they decide the score. <b>Pflegehinweis</b>: no history for years, an overdue appointment;
/// they are listed separately and do not touch the score.
/// </summary>
public enum QualityCategory { DataQuality, CareHint }

/// <param name="Company">The contact's company (for the list's detail column), null when none.</param>
/// <param name="Phone">The first phone number as typed, null when none.</param>
/// <param name="Ignored">True for an issue the user marked as "ignore" (only returned when asked for).</param>
public sealed record QualityIssue(long ContactId, string DisplayName, QualityIssueKind Kind, string Detail,
    string? Company = null, string? Phone = null, bool Ignored = false)
{
    public QualityCategory Category => QualityKinds.CategoryOf(Kind);
    public int Weight => QualityKinds.WeightOf(Kind);
}

/// <summary>Score bands in words; the thresholds are shown on the data care page.</summary>
public enum QualityBand { VeryGood, Good, Fair, Poor }

/// <summary>Category, weight and score bands of the issue kinds.</summary>
public static class QualityKinds
{
    /// <summary>A contact's damage is (sum of the weights of its data quality issues) / this, at most 1.</summary>
    public const int DamageDivisor = 4;

    public static QualityCategory CategoryOf(QualityIssueKind kind) =>
        kind is QualityIssueKind.NoHistoryForYears or QualityIssueKind.OverdueOpenActivity ? QualityCategory.CareHint : QualityCategory.DataQuality;

    /// <summary>1 = cosmetic (first name, status), 2 = incomplete (phone, email, address, ZIP/city), 3 = wrong (invalid value, no name at all).</summary>
    public static int WeightOf(QualityIssueKind kind) => kind switch
    {
        QualityIssueKind.MissingLastNameAndCompany or QualityIssueKind.InvalidEmail or QualityIssueKind.InvalidPhone => 3,
        QualityIssueKind.MissingPhone or QualityIssueKind.MissingEmail or QualityIssueKind.MissingAddress
            or QualityIssueKind.MissingZipOrCity or QualityIssueKind.OverdueOpenActivity => 2,
        _ => 1,
    };

    public static QualityBand BandOf(int score) => score switch
    {
        >= 95 => QualityBand.VeryGood,
        >= 85 => QualityBand.Good,
        >= 70 => QualityBand.Fair,
        _ => QualityBand.Poor,
    };
}

/// <param name="Score">0..100: 100 minus the share of "damaged" contacts in percent; see <see cref="DataQualityService"/>. Only data quality counts.</param>
/// <param name="ContactsWithIssues">Contacts with at least one (not ignored) <b>data quality</b> issue.</param>
/// <param name="Counts">Number of (not ignored) issues per kind; every kind is present (0 when none).</param>
/// <param name="Issues">Data quality and care hints; with includeIgnored also the ignored ones (flagged).</param>
/// <param name="ContactsWithCareHints">Contacts with at least one (not ignored) care hint.</param>
/// <param name="IgnoredCount">Number of issues that were left out because the user ignored them.</param>
/// <param name="CheckedAt">When the report was made (local time).</param>
public sealed record QualityReport(int ContactCount, int ContactsWithIssues, int Score,
    IReadOnlyDictionary<QualityIssueKind, int> Counts, IReadOnlyList<QualityIssue> Issues,
    int ContactsWithCareHints = 0, int IgnoredCount = 0, DateTimeOffset? CheckedAt = null);

/// <param name="Reason">Description of the rule(s) that link the group in the current language, e.g. "Same company and ZIP code".</param>
/// <param name="Confidence">0..100, the best rule that links the group.</param>
/// <param name="ContactIds">Ascending.</param>
/// <param name="Ignored">True for a group the user marked "not duplicates" (only returned when asked for).</param>
/// <param name="RuleKeys">The rules as stable keys ("email", "companyZip", "phone", "nameCity"), best first; the text of a rule is <see cref="DuplicateRules.Text"/>.</param>
public sealed record DuplicateGroup(string Reason, int Confidence, IReadOnlyList<long> ContactIds, bool Ignored = false, IReadOnlyList<string>? RuleKeys = null);

/// <summary>The keys of the duplicate rules and their texts.</summary>
public static class DuplicateRules
{
    public const string CompanyZip = "companyZip", Email = "email", Phone = "phone", NameCity = "nameCity";

    /// <summary>The text of a rule in the current language ("Same email address").</summary>
    public static string Text(string key) => Loc.Get("Duplicates.Rule." + key);
}

/// <summary>
/// Read-only checks over the active (not deleted) contacts: missing and implausible values, stale contacts, overdue activities,
/// and duplicate candidates. Nothing here changes data; merging is <see cref="ContactMergeService"/>.
/// </summary>
/// <remarks>
/// Score (data quality only, care hints do not count): every issue has a weight (1 = cosmetic, 2 = incomplete, 3 = wrong); a contact's
/// damage is min(1, sum of its weights / 4), so one missing email counts as half a damaged contact and one invalid value as three quarters;
/// score = round(100 × (1 − damaged contacts / all contacts)). No contacts = 100. Example: 99 of 400 contacts miss an email → 88, "Gut".
/// Issues the user ignored are left out.
/// </remarks>
public sealed class DataQualityService
{
    /// <summary>A contact without any history for this long counts as stale ("NoHistoryForYears").</summary>
    public const int StaleYears = 2;

    private const string RuleCompanyZip = DuplicateRules.CompanyZip;
    private const string RuleEmail = DuplicateRules.Email;
    private const string RulePhone = DuplicateRules.Phone;
    private const string RuleNameCity = DuplicateRules.NameCity;

    private static readonly Dictionary<string, int> RuleConfidence = new()
    {
        [RuleEmail] = 90, [RuleCompanyZip] = 80, [RulePhone] = 70, [RuleNameCity] = 60,
    };

    private static readonly Regex EmailPattern = new(@"^[^@\s]+@[^@\s]+\.[^@\s.]{2,}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex PhoneChars = new(@"^[+()\d\s/.\-]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly RegardDatabase _db;
    private readonly TimeProvider _time;

    public DataQualityService(RegardDatabase db, TimeProvider? time = null)
    {
        _db = db;
        _time = time ?? TimeProvider.System;
    }

    // ---- model loaded once per run ----

    private sealed class Row
    {
        public long Id;
        public string? First, Last, Company, Status;
        public string Kind = "";
        public DateTimeOffset Created;
        public List<string> Phones = new();       // as typed
        public List<string> PhonesNorm = new();
        public List<string> Emails = new();
        public List<(string? Street, string? Zip, string? City)> Addresses = new();
        public string Name => ContactSearch.DisplayName(First, Last, Company, Emails.FirstOrDefault(), Phones.FirstOrDefault());
    }

    /// <param name="only">Load just these contacts (ids come from the database, so they are inlined); null = all active contacts.</param>
    private async Task<List<Row>> LoadAsync(SqliteConnection conn, CancellationToken ct, IReadOnlyCollection<long>? only = null)
    {
        var rows = new Dictionary<long, Row>();
        var idList = only == null ? null : string.Join(",", only);
        var filter = idList == null ? "" : $" AND id IN ({idList})";
        var childFilter = idList == null ? "" : $" WHERE contact_id IN ({idList})";
        if (only is { Count: 0 }) return [];
        await using (var cmd = conn.Cmd($"SELECT id,kind,first_name,last_name,company,status_code,created_at FROM contact WHERE deleted_at IS NULL{filter} ORDER BY id"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                rows[r.GetInt64(0)] = new Row { Id = r.GetInt64(0), Kind = r.GetString(1), First = r.Str(2), Last = r.Str(3), Company = r.Str(4), Status = r.Str(5), Created = r.Date(6) };

        await using (var cmd = conn.Cmd($"SELECT contact_id,number,normalized FROM phone{childFilter} ORDER BY id"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                if (rows.TryGetValue(r.GetInt64(0), out var row)) { row.Phones.Add(r.GetString(1)); row.PhonesNorm.Add(r.GetString(2)); }

        await using (var cmd = conn.Cmd($"SELECT contact_id,address FROM email{childFilter} ORDER BY id"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                if (rows.TryGetValue(r.GetInt64(0), out var row)) row.Emails.Add(r.GetString(1));

        await using (var cmd = conn.Cmd($"SELECT contact_id,street,zip,city FROM address{childFilter} ORDER BY id"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                if (rows.TryGetValue(r.GetInt64(0), out var row)) row.Addresses.Add((r.Str(1), r.Str(2), r.Str(3)));

        return rows.Values.ToList();
    }

    // ---- analysis ----

    public Task<QualityReport> AnalyzeAsync(CancellationToken ct = default) => AnalyzeAsync(false, ct);

    /// <param name="includeIgnored">Also return the issues the user ignored (flagged <see cref="QualityIssue.Ignored"/>); they never count for the score.</param>
    public async Task<QualityReport> AnalyzeAsync(bool includeIgnored, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await LoadAsync(conn, ct);
        var ignoredSet = await LoadIgnoredAsync(conn, ct);
        var now = _time.GetLocalNow();
        var staleBefore = now.AddYears(-StaleYears);
        var startOfToday = new DateTimeOffset(now.Date, _time.LocalTimeZone.GetUtcOffset(now.Date));

        // newest real history entry per contact ("Contact changed" entries, in any language, are bookkeeping, not contact history)
        var lastHistory = new Dictionary<long, DateTimeOffset>();
        var changedTexts = HistoryTexts.ContactChangedInAllLanguages;
        await using (var cmd = conn.Cmd(
            $"SELECT contact_id, occurred_at FROM history WHERE NOT (type=@o AND subject IN ({string.Join(",", changedTexts.Select((_, i) => "@s" + i))}))",
            changedTexts.Select((t, i) => ("s" + i, (object?)t)).Append(("o", (object?)HistoryTypes.Other)).ToArray()))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                var at = r.Date(1);
                var id = r.GetInt64(0);
                if (!lastHistory.TryGetValue(id, out var known) || at > known) lastHistory[id] = at;
            }

        var overdue = new Dictionary<long, List<(DateTimeOffset Start, string Subject)>>();
        await using (var cmd = conn.Cmd("""
            SELECT ac.contact_id, a.start, a.subject FROM activity a JOIN activity_contact ac ON ac.activity_id=a.id
            WHERE a.done_at IS NULL ORDER BY a.start
            """))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                var start = r.Date(1);
                if (start >= startOfToday) continue;
                var id = r.GetInt64(0);
                if (!overdue.TryGetValue(id, out var list)) overdue[id] = list = new();
                list.Add((start, r.GetString(2)));
            }

        var issues = new List<QualityIssue>();
        var damage = 0.0;
        var withIssues = 0;
        var withCare = 0;
        var ignoredCount = 0;
        foreach (var c in rows)
        {
            var counted = new List<QualityIssue>();   // not ignored
            void Add(QualityIssueKind kind, string detail)
            {
                var ignored = ignoredSet.Contains((c.Id, kind));
                var issue = new QualityIssue(c.Id, c.Name, kind, detail, string.IsNullOrWhiteSpace(c.Company) ? null : c.Company,
                    c.Phones.Count > 0 ? c.Phones[0] : null, ignored);
                if (ignored) { ignoredCount++; if (includeIgnored) issues.Add(issue); }
                else { counted.Add(issue); issues.Add(issue); }
            }

            var hasLast = !string.IsNullOrWhiteSpace(c.Last);
            var hasCompany = !string.IsNullOrWhiteSpace(c.Company);
            if (!hasLast && !hasCompany) Add(QualityIssueKind.MissingLastNameAndCompany, Loc.Get("Quality.Detail.NoNameNoCompany"));
            if (hasLast && string.IsNullOrWhiteSpace(c.First)) Add(QualityIssueKind.MissingFirstName, Loc.Get("Quality.Detail.NoFirstName"));

            if (c.Phones.Count == 0) Add(QualityIssueKind.MissingPhone, Loc.Get("Quality.Detail.NoPhone"));
            foreach (var (number, i) in c.Phones.Select((n, i) => (n, i)))
                if (!IsPlausiblePhone(number, c.PhonesNorm[i])) Add(QualityIssueKind.InvalidPhone, Loc.Format("Quality.Detail.BadPhone", number));

            if (c.Emails.Count == 0) Add(QualityIssueKind.MissingEmail, Loc.Get("Quality.Detail.NoEmail"));
            foreach (var mail in c.Emails)
                if (!EmailPattern.IsMatch(mail.Trim())) Add(QualityIssueKind.InvalidEmail, Loc.Format("Quality.Detail.BadEmail", mail));

            if (c.Addresses.Count == 0) Add(QualityIssueKind.MissingAddress, Loc.Get("Quality.Detail.NoAddress"));
            else if (!c.Addresses.Any(a => !string.IsNullOrWhiteSpace(a.Zip) && !string.IsNullOrWhiteSpace(a.City)))
            {
                var a = c.Addresses[0];
                var missing = Loc.Get(string.IsNullOrWhiteSpace(a.Zip) && string.IsNullOrWhiteSpace(a.City) ? "Quality.Detail.ZipAndCity" : string.IsNullOrWhiteSpace(a.Zip) ? "Quality.Detail.Zip" : "Quality.Detail.City");
                Add(QualityIssueKind.MissingZipOrCity, Loc.Format("Quality.Detail.AddressWithout", missing));
            }

            if (string.IsNullOrWhiteSpace(c.Status)) Add(QualityIssueKind.NoStatus, Loc.Get("Quality.Detail.NoStatus"));

            if (lastHistory.TryGetValue(c.Id, out var last))
            {
                if (last < staleBefore) Add(QualityIssueKind.NoHistoryForYears, Loc.Format("Quality.Detail.LastHistory", last));
            }
            else if (c.Created < staleBefore)
                Add(QualityIssueKind.NoHistoryForYears, Loc.Format("Quality.Detail.NoHistory", c.Created));

            if (overdue.TryGetValue(c.Id, out var late))
                foreach (var (start, subject) in late)
                    Add(QualityIssueKind.OverdueOpenActivity, Loc.Format("Quality.Detail.Overdue", string.IsNullOrWhiteSpace(subject) ? Loc.Get("Quality.Detail.NoSubject") : subject, start));

            var quality = counted.Where(i => i.Category == QualityCategory.DataQuality).ToList();
            if (quality.Count > 0)
            {
                withIssues++;
                damage += Math.Min(1.0, quality.Sum(i => i.Weight) / (double)QualityKinds.DamageDivisor);
            }
            if (counted.Any(i => i.Category == QualityCategory.CareHint)) withCare++;
        }

        var counts = Enum.GetValues<QualityIssueKind>().ToDictionary(k => k, k => issues.Count(i => i.Kind == k && !i.Ignored));
        var score = rows.Count == 0 ? 100 : (int)Math.Round(100.0 * (1.0 - damage / rows.Count), MidpointRounding.AwayFromZero);
        return new QualityReport(rows.Count, withIssues, Math.Clamp(score, 0, 100), counts, issues, withCare, ignoredCount, now);
    }

    // ---- "ignore": persisted per contact and kind ----

    private static async Task<HashSet<(long, QualityIssueKind)>> LoadIgnoredAsync(SqliteConnection conn, CancellationToken ct)
    {
        var set = new HashSet<(long, QualityIssueKind)>();
        await using var cmd = conn.Cmd("SELECT contact_id, kind FROM quality_ignore");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            if (Enum.TryParse<QualityIssueKind>(r.GetString(1), out var kind)) set.Add((r.GetInt64(0), kind));
        return set;
    }

    /// <summary>Marks "this kind of issue at this contact" as accepted: it leaves the list and the score until <see cref="UnignoreAsync"/>.</summary>
    public async Task IgnoreAsync(long contactId, QualityIssueKind kind, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        if (await conn.CountAsync("SELECT COUNT(*) FROM contact WHERE id=@id AND deleted_at IS NULL", ("id", contactId)) == 0)
            throw RegardValidationException.Missing("Quality.Error.Contact", contactId);
        await conn.ExecAsync("INSERT OR IGNORE INTO quality_ignore(contact_id,kind,created_at) VALUES(@c,@k,@t)",
            ("c", contactId), ("k", kind.ToString()), ("t", Iso.Format(_time.GetLocalNow())));
    }

    /// <summary>Takes the issue back into the report. Returns false when it was not ignored.</summary>
    public async Task<bool> UnignoreAsync(long contactId, QualityIssueKind kind, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        var before = await conn.CountAsync("SELECT COUNT(*) FROM quality_ignore");
        await conn.ExecAsync("DELETE FROM quality_ignore WHERE contact_id=@c AND kind=@k", ("c", contactId), ("k", kind.ToString()));
        return await conn.CountAsync("SELECT COUNT(*) FROM quality_ignore") < before;
    }

    /// <summary>All ignored (contact, kind) pairs.</summary>
    public async Task<IReadOnlyList<(long ContactId, QualityIssueKind Kind)>> ListIgnoredAsync(CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        return (await LoadIgnoredAsync(conn, ct)).OrderBy(x => x.Item1).ThenBy(x => x.Item2).Select(x => (x.Item1, x.Item2)).ToList();
    }

    private static bool IsPlausiblePhone(string number, string normalized)
    {
        var text = number.Trim();
        if (!PhoneChars.IsMatch(text)) return false;
        var digits = text.Count(char.IsDigit);
        return digits is >= 5 and <= 15 && normalized.Length > 0;
    }

    // ---- duplicates ----
    //
    // Two contacts are linked by a rule only when they could be the same real thing:
    //  - same company (legal form ignored) + same ZIP: unless both are different people (colleagues are no duplicates)
    //  - same email address: unless both are different people. A generic address (info@, office@ ...) never links two people, only two
    //    company records or the same person twice
    //  - same phone number (6+ digits): only the same person twice or two company records; a central number is shared by colleagues
    //  - same last name, first name and city
    // Links form groups, but a group never mixes different companies (no chaining over a shared address into another firm).

    private static readonly HashSet<string> GenericMailboxes = new(StringComparer.OrdinalIgnoreCase)
    {
        "info", "office", "kontakt", "mail", "zentrale", "vertrieb", "service", "sales",
    };

    private enum PersonRelation { Same, Different, Unknown }

    private static bool HasPerson(Row r) => !string.IsNullOrWhiteSpace(r.Last) || !string.IsNullOrWhiteSpace(r.First);

    /// <summary>Same: both have a person name and the names agree. Different: both have names and they disagree. Unknown: one side is a company record.</summary>
    private static PersonRelation Relation(Row a, Row b)
    {
        if (!HasPerson(a) || !HasPerson(b)) return PersonRelation.Unknown;
        var la = LooseName(a.Last);
        var lb = LooseName(b.Last);
        if (la.Length > 0 && lb.Length > 0 && la != lb) return PersonRelation.Different;
        var fa = LooseName(a.First);
        var fb = LooseName(b.First);
        if (fa.Length > 0 && fb.Length > 0 && !FirstNamesAgree(fa, fb)) return PersonRelation.Different;
        return PersonRelation.Same;
    }

    private static bool FirstNamesAgree(string a, string b) => a == b || (a.Length == 1 && b.StartsWith(a, StringComparison.Ordinal)) || (b.Length == 1 && a.StartsWith(b, StringComparison.Ordinal));

    /// <summary>Folded name with the usual spelling variants removed, so Maier, Meier, Mayer and Meyer are one name.</summary>
    public static string LooseName(string? name)
    {
        var f = TextFold.Fold(name).Trim().Replace(".", "");
        if (f.Length == 0) return "";
        f = f.Replace("ph", "f", StringComparison.Ordinal).Replace("dt", "t", StringComparison.Ordinal)
            .Replace("ay", "ei", StringComparison.Ordinal).Replace("ey", "ei", StringComparison.Ordinal).Replace("ai", "ei", StringComparison.Ordinal)
            .Replace("y", "i", StringComparison.Ordinal);
        var sb = new System.Text.StringBuilder();
        foreach (var ch in f) if (sb.Length == 0 || sb[^1] != ch) sb.Append(ch);   // mm -> m, ss -> s
        if (sb.Length > 3 && sb[^1] == 'd') sb[^1] = 't';
        return sb.ToString();
    }

    private static bool IsGenericMailbox(string email)
    {
        var at = email.IndexOf('@');
        return at > 0 && GenericMailboxes.Contains(email[..at].Trim());
    }

    private static IEnumerable<string> EmailsOf(Row r) => r.Emails.Select(e => e.Trim().ToLowerInvariant()).Where(e => e.Length > 0);

    private static IEnumerable<string> Keys(string rule, Row r)
    {
        switch (rule)
        {
            case RuleCompanyZip:
                var company = NormalizeCompany(r.Company);
                return company.Length == 0
                    ? []
                    : r.Addresses.Where(a => !string.IsNullOrWhiteSpace(a.Zip)).Select(a => company + "|" + a.Zip!.Trim());
            case RuleEmail: return EmailsOf(r);
            case RulePhone: return r.PhonesNorm.Where(p => p.Length >= 6);
            default:
                var last = TextFold.Fold(r.Last).Trim();
                var first = TextFold.Fold(r.First).Trim();
                if (last.Length == 0 || first.Length == 0) return [];
                return r.Addresses.Where(a => !string.IsNullOrWhiteSpace(a.City)).Select(a => last + "|" + first + "|" + TextFold.Fold(a.City).Trim());
        }
    }

    /// <summary>Does <paramref name="rule"/> really link these two (they share a key of that rule)?</summary>
    private static bool Accept(string rule, Row a, Row b)
    {
        var relation = Relation(a, b);
        switch (rule)
        {
            case RuleCompanyZip:
                return relation != PersonRelation.Different;
            case RuleEmail:
                var shared = EmailsOf(a).Intersect(EmailsOf(b)).ToList();
                return shared.Any(e => IsGenericMailbox(e) ? CompanyRecords(a, b) || relation == PersonRelation.Same : relation != PersonRelation.Different);
            case RulePhone:
                return CompanyRecords(a, b) || relation == PersonRelation.Same;
            default:
                return true;
        }
    }

    private static bool CompanyRecords(Row a, Row b) => !HasPerson(a) && !HasPerson(b);

    private static readonly string[] Rules = [RuleEmail, RuleCompanyZip, RulePhone, RuleNameCity];

    public Task<IReadOnlyList<DuplicateGroup>> FindDuplicatesAsync(CancellationToken ct = default) => FindDuplicatesAsync(false, ct);

    /// <param name="includeIgnored">Also return the groups the user marked "not duplicates" (flagged <see cref="DuplicateGroup.Ignored"/>).</param>
    public async Task<IReadOnlyList<DuplicateGroup>> FindDuplicatesAsync(bool includeIgnored, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await LoadAsync(conn, ct);
        var byId = rows.ToDictionary(r => r.Id);
        var links = new List<(long A, long B, string Rule)>();
        foreach (var rule in Rules)
            Bucket(rows, r => Keys(rule, r), rule, links, (a, b) => !Accept(rule, a, b));

        // union-find, strongest rules first; a union that would put two different companies into one group is skipped
        var parent = new Dictionary<long, long>();
        var companies = new Dictionary<long, HashSet<string>>();
        long Find(long x) { while (parent.TryGetValue(x, out var p) && p != x) { parent[x] = parent[p]; x = parent[x]; } return x; }
        var accepted = new List<(long A, long B, string Rule)>();
        foreach (var link in links.OrderByDescending(l => RuleConfidence[l.Rule]).ThenBy(l => l.A).ThenBy(l => l.B))
        {
            foreach (var id in new[] { link.A, link.B })
                if (parent.TryAdd(id, id))
                {
                    var c = NormalizeCompany(byId[id].Company);
                    companies[id] = c.Length == 0 ? [] : [c];
                }
            var ra = Find(link.A);
            var rb = Find(link.B);
            if (ra != rb)
            {
                var union = new HashSet<string>(companies[ra]);
                union.UnionWith(companies[rb]);
                if (union.Count > 1) continue;
                var root = Math.Min(ra, rb);
                parent[Math.Max(ra, rb)] = root;
                companies[root] = union;
            }
            accepted.Add(link);
        }

        var groups = new Dictionary<long, (SortedSet<long> Ids, HashSet<string> Rules)>();
        foreach (var id in parent.Keys)
        {
            var root = Find(id);
            if (!groups.TryGetValue(root, out var g)) groups[root] = g = (new SortedSet<long>(), new HashSet<string>());
            g.Ids.Add(id);
        }
        foreach (var (a, _, rule) in accepted) groups[Find(a)].Rules.Add(rule);

        var ignored = await LoadIgnoredGroupsAsync(conn, ct);
        return groups.Values
            .Where(g => g.Ids.Count > 1 && g.Rules.Count > 0)
            .Select(g =>
            {
                var rules = g.Rules.OrderByDescending(r => RuleConfidence[r]).ToList();
                var ids = g.Ids.ToList();
                return new DuplicateGroup(string.Join(" + ", rules.Select(DuplicateRules.Text)), RuleConfidence[rules[0]], ids, ignored.Any(set => ids.All(set.Contains)), rules);
            })
            .Where(g => includeIgnored || !g.Ignored)
            .OrderByDescending(g => g.Confidence).ThenBy(g => g.ContactIds[0])
            .ToList();
    }

    private static void Bucket(List<Row> rows, Func<Row, IEnumerable<string>> keys, string rule, List<(long, long, string)> links,
        Func<Row, Row, bool>? skip = null)
    {
        var buckets = new Dictionary<string, List<Row>>();
        foreach (var r in rows)
            foreach (var key in keys(r).Distinct())
            {
                if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new();
                list.Add(r);
            }
        var seen = new HashSet<(long, long)>();
        foreach (var list in buckets.Values.Where(l => l.Count > 1))
            for (var i = 0; i < list.Count; i++)
                for (var j = i + 1; j < list.Count; j++)
                    if ((skip == null || !skip(list[i], list[j])) && seen.Add((list[i].Id, list[j].Id)))
                        links.Add((list[i].Id, list[j].Id, rule));
    }

    // ---- "these are no duplicates": persisted per group of contact ids ----

    private static string GroupKey(IEnumerable<long> ids) => string.Join(',', ids.Distinct().OrderBy(i => i));

    private static async Task<List<HashSet<long>>> LoadIgnoredGroupsAsync(SqliteConnection conn, CancellationToken ct)
    {
        var list = new List<HashSet<long>>();
        await using var cmd = conn.Cmd("SELECT ids FROM duplicate_ignore");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(r.GetString(0).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : -1).ToHashSet());
        return list;
    }

    /// <summary>
    /// Marks a group of contacts as "not duplicates": it leaves the list (<see cref="FindDuplicatesAsync(CancellationToken)"/>) until
    /// <see cref="UnignoreDuplicateGroupAsync"/>. A group that gets a new member later shows up again.
    /// </summary>
    public async Task IgnoreDuplicateGroupAsync(IReadOnlyList<long> contactIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(contactIds);
        var ids = contactIds.Distinct().OrderBy(i => i).ToList();
        if (ids.Count < 2)
            throw RegardValidationException.Of("Duplicates.Error.Group");
        await using var conn = await _db.OpenConnectionAsync(ct);
        foreach (var id in ids)
            if (await conn.CountAsync("SELECT COUNT(*) FROM contact WHERE id=@id AND deleted_at IS NULL", ("id", id)) == 0)
                throw RegardValidationException.Missing("Duplicates.Error.Contact", id);
        await conn.ExecAsync("INSERT OR IGNORE INTO duplicate_ignore(ids,created_at) VALUES(@k,@t)",
            ("k", GroupKey(ids)), ("t", Iso.Format(_time.GetLocalNow())));
    }

    /// <summary>Takes the group back into the list. Returns false when it was not ignored.</summary>
    public async Task<bool> UnignoreDuplicateGroupAsync(IReadOnlyList<long> contactIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(contactIds);
        await using var conn = await _db.OpenConnectionAsync(ct);
        return await conn.ExecAsync("DELETE FROM duplicate_ignore WHERE ids=@k", ("k", GroupKey(contactIds))) > 0;
    }

    /// <summary>The groups that were ignored, oldest first (each as its sorted contact ids).</summary>
    public async Task<IReadOnlyList<IReadOnlyList<long>>> ListIgnoredDuplicateGroupsAsync(CancellationToken ct = default)
    {
        await using var conn = await _db.OpenConnectionAsync(ct);
        return (await LoadIgnoredGroupsAsync(conn, ct)).Select(g => (IReadOnlyList<long>)g.OrderBy(i => i).ToList()).ToList();
    }

    /// <summary>Folded company name without legal forms ("Müller Maschinenbau GmbH &amp; Co. KG" and "Mueller Maschinenbau" are equal).</summary>
    public static string NormalizeCompany(string? company) => ContactKeys.Company(company);

    /// <summary>
    /// The id of an active contact that <paramref name="candidate"/> would duplicate, or null. The same rules as the duplicate search:
    /// a colleague at the same company is not the same contact, a generic address (info@) or a central phone number never makes two people one.
    /// Used for "add if it does not exist yet".
    /// </summary>
    public async Task<long?> FindExistingAsync(Contact candidate, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        await using var conn = await _db.OpenConnectionAsync(ct);

        var row = new Row
        {
            Id = 0, First = candidate.FirstName, Last = candidate.LastName, Company = candidate.Company, Kind = candidate.Kind ?? "",
            Phones = candidate.Phones.Select(p => p.Number).ToList(),
            PhonesNorm = candidate.Phones.Select(p => string.IsNullOrEmpty(p.Normalized) ? TextFold.NormalizePhone(p.Number) : p.Normalized).ToList(),
            Emails = candidate.Emails.Select(e => e.Address).ToList(),
            Addresses = candidate.Addresses.Select(a => (a.Street, a.Zip, a.City)).ToList(),
        };

        // Only contacts that share a key with the candidate can be duplicates: find them through indexes (email, phone, ZIP + company key,
        // name key) and load just those, so the cost does not depend on how many contacts there are.
        var ids = new HashSet<long>();
        async Task Collect(string sql, params (string, object?)[] args)
        {
            await using var cmd = conn.Cmd(sql, args);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) ids.Add(r.GetInt64(0));
        }
        foreach (var mail in EmailsOf(row).Distinct())
            await Collect("SELECT contact_id FROM email WHERE address = @a COLLATE NOCASE", ("a", mail));
        foreach (var number in row.PhonesNorm.Where(p => p.Length >= 6).Distinct())
            await Collect("SELECT contact_id FROM phone WHERE normalized = @n", ("n", number));
        var companyKey = ContactKeys.Company(row.Company);
        if (companyKey.Length > 0)
            foreach (var zip in row.Addresses.Where(a => !string.IsNullOrWhiteSpace(a.Zip)).Select(a => a.Zip!.Trim()).Distinct())
                await Collect("SELECT k.contact_id FROM contact_key k WHERE k.company_key = @c AND EXISTS (SELECT 1 FROM address a WHERE a.contact_id = k.contact_id AND a.zip = @z)",
                    ("c", companyKey), ("z", zip));
        var nameKey = ContactKeys.Name(row.First, row.Last);
        if (nameKey.Length > 0)
            await Collect("SELECT contact_id FROM contact_key WHERE name_key = @n", ("n", nameKey));

        var rows = await LoadAsync(conn, ct, ids);
        foreach (var rule in Rules)   // strongest first
        {
            var keys = Keys(rule, row).ToHashSet();
            if (keys.Count == 0) continue;
            foreach (var r in rows)
                if (Keys(rule, r).Any(keys.Contains) && Accept(rule, row, r)) return r.Id;
        }
        return null;
    }
}
