using System.Security.Cryptography;
using System.Text;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Regard.Core.Data;
using Regard.Core.Search;
using Regard.Localization;

namespace Regard.Core.Demo;

public sealed record DemoDataResult(bool Generated, int Contacts, int HistoryEntries, int Activities, int Attachments, int Notes);

/// <summary>
/// Generates fictional demo data (companies, people and towns in the south of Germany; the wording is English or German, whichever
/// language is in effect when the data is generated).
/// Deterministic (seeded random); only the dates are relative to "now". Never uses real names or companies.
/// Phone subscriber numbers always start with 555, emails use example.com / example.org only.
/// Appointments and history fall on working days (Mon–Fri, no Baden-Württemberg holidays) between 08:00 and 17:00 outside 12:00–13:00.
/// </summary>
public static class DemoDataGenerator
{
    private const int Seed = 20260101;
    private const string MarkerFile = "demo.marker";



    // Invented words only (no real surname + trade), so no demo company can be mistaken for a real one.
    private static readonly string[] CompanyNames =
    {
        "Arvenhof", "Lindtal", "Kestro", "Brevik", "Tolmar", "Veltran", "Orlenz", "Sandrik", "Mervalis", "Falkorn", "Quendel", "Rissbach",
        "Tavaro", "Uhlmar", "Wendrik", "Zandor", "Belvora", "Corvento", "Dalmero", "Elvaris", "Farnholt", "Glimmar", "Halvera", "Ivendorf",
        "Jorvik", "Kalvento", "Lorbach", "Marvolt", "Nerivo", "Ostrava", "Pelmor", "Quorin", "Ravenau", "Selmora", "Torvik", "Ulmenau",
        "Valdorn", "Westrim", "Xandel", "Yarvos", "Zelmar", "Altrun", "Borvane", "Cestrin", "Dornvik", "Eskader", "Fendral", "Garnholt",
        "Hevland", "Irmendal", "Jelmark", "Korvana", "Lanzor", "Melvik", "Norvand", "Orvelt", "Pandrik", "Rulvern", "Silvaro", "Tarnhof",
        "Umbrel", "Venzor", "Wolmar", "Zirvano", "Alvenau", "Brandorf", "Calvern", "Drevolt", "Emlinger", "Frondal",
    };

    // Invented company names get a neutral trade word (English words that read the same in every language).
    private static readonly string[] Branches =
    {
        "Logistics", "Consulting", "Engineering", "Systems", "Solutions", "Trading", "Design", "Services", "Software", "Industries",
        "Partners", "Foods", "Mobility", "Energy", "Media", "Health", "Metals", "Packaging", "Textiles", "Labs",
    };

    private static readonly string[] LegalForms = { "GmbH", "GmbH", "GmbH", "GmbH & Co. KG", "GmbH & Co. KG", "AG", "KG", "e.K.", "OHG", "" };





    /// <summary>Job titles as (masculine, feminine) in the current language: the grammatical gender follows the salutation. Titles without a gendered form are the same twice.</summary>
    public static (string Male, string Female)[] JobTitles =>
        DemoContent.Items("Demo.JobTitles", ';').Select(t => t.Split('/') is { Length: 2 } p ? (p[0], p[1]) : (t, t)).ToArray();

    private static string JobTitle((string Male, string Female) title, bool female) => female ? title.Female : title.Male;
    private static string[] Departments => DemoContent.Items("Demo.Departments", ';');
    private static string[] PrimaryTags => DemoContent.Items("Demo.Tags.Primary", ';');
    private static string[] InterestTags => DemoContent.Items("Demo.Tags.Interest", ';');
    private static string[] NoteTexts => DemoContent.Items("Demo.NoteTexts", ';');

    // Subjects, details and attachments of history entries and appointments come from DemoContent (subject groups).

    public static async Task<DemoDataResult> EnsureDemoDataAsync(string dataDir, bool reset, TimeProvider? time = null, CancellationToken ct = default)
    {
        time ??= TimeProvider.System;
        var marker = Path.Combine(dataDir, MarkerFile);
        if (reset && Directory.Exists(dataDir) && File.Exists(Path.Combine(dataDir, RegardDatabase.DatabaseFileName)))
        {
            if (!File.Exists(marker))
                throw new InvalidOperationException("Refusing to reset a data folder that was not created by the demo generator.");
            foreach (var f in new[] { "regard.db", "regard.db-wal", "regard.db-shm" })
                File.Delete(Path.Combine(dataDir, f));
            var att = Path.Combine(dataDir, "attachments");
            if (Directory.Exists(att)) Directory.Delete(att, recursive: true);
        }

        var db = RegardDatabase.Open(dataDir);
        await using var conn = await db.OpenConnectionAsync(ct);
        if (await conn.CountAsync("SELECT COUNT(*) FROM contact") > 0)
            return await SummaryAsync(conn, generated: false);

        // The demo flag goes into the database first: a generation that is interrupted must never leave contacts without it
        // (DemoGuard refuses to start the demo mode on a database that has contacts but no flag).
        await MetaStore.SetAsync(db, DemoGuard.MetaKey, "1", ct);
        var gen = new Generator(db, conn, time, new Random(Seed));
        await gen.RunAsync(ct);
        await File.WriteAllTextAsync(marker, "Created by Regard demo data generator. Safe to delete and regenerate.\n", ct);
        return await SummaryAsync(conn, generated: true);
    }

    private static async Task<DemoDataResult> SummaryAsync(SqliteConnection conn, bool generated) => new(
        generated,
        (int)await conn.CountAsync("SELECT COUNT(*) FROM contact"),
        (int)await conn.CountAsync("SELECT COUNT(*) FROM history"),
        (int)await conn.CountAsync("SELECT COUNT(*) FROM activity"),
        (int)await conn.CountAsync("SELECT COUNT(*) FROM attachment"),
        (int)await conn.CountAsync("SELECT COUNT(*) FROM note"));

    private sealed class Generator
    {
        private readonly RegardDatabase _db;
        private readonly SqliteConnection _conn;
        private readonly TimeProvider _time;
        private readonly Random _rnd;
        private readonly DateTimeOffset _now;
        private readonly List<long> _contactIds = new();
        private readonly List<(long Id, string Company)> _contacts = new();
        private readonly List<DateTime> _contactCreated = new();   // parallel to _contactIds (local date of created_at)
        private readonly List<(string Owner, long Id, DemoAttachment Kind, string Subject)> _attachCandidates = new();
        private int _offerNumber = 1000;

        private string NextOffer() => DemoContent.QuotePrefix + _offerNumber++;

        private DemoTopic PickTopic(DemoTopic[] topics)
        {
            var roll = _rnd.Next(topics.Sum(t => t.Weight));
            foreach (var t in topics)
            {
                if (roll < t.Weight) return t;
                roll -= t.Weight;
            }
            return topics[^1];
        }

        /// <summary>Subject of a topic with offer number / company filled in.</summary>
        private string SubjectOf(DemoTopic topic, string company) =>
            Pick(topic.Subjects).Replace("{n}", NextOffer()).Replace("{c}", company);

        /// <summary>A random working day in [lo, hi] (dates); searches forward, then backward, from a random day.</summary>
        private DateTime RandomWorkday(DateTime lo, DateTime hi)
        {
            lo = lo.Date;
            hi = hi.Date;
            var span = (int)(hi - lo).TotalDays;
            var day = lo.AddDays(_rnd.Next(span + 1));
            for (var k = 0; day.AddDays(k) <= hi; k++)
                if (DemoCalendar.IsWorkingDay(day.AddDays(k))) return day.AddDays(k);
            for (var k = 1; day.AddDays(-k) >= lo; k++)
                if (DemoCalendar.IsWorkingDay(day.AddDays(-k))) return day.AddDays(-k);
            return day;
        }

        /// <summary>First working day on or after <paramref name="day"/>.</summary>
        private static DateTime NextWorkday(DateTime day)
        {
            day = day.Date;
            while (!DemoCalendar.IsWorkingDay(day)) day = day.AddDays(1);
            return day;
        }

        /// <summary>Start of an appointment of <paramref name="minutes"/> on <paramref name="day"/>: quarter-hour grid, 08:00–17:00, not touching 12:00–13:00.</summary>
        private DateTime Slot(DateTime day, int minutes)
        {
            var starts = new List<int>();
            for (var m = 8 * 60; m + minutes <= 17 * 60; m += 15)
                if (m + minutes <= 12 * 60 || m >= 13 * 60) starts.Add(m);
            return day.Date.AddMinutes(Pick(starts));
        }

        private int Duration(string historyType) => historyType switch
        {
            HistoryTypes.Call => 15 + 5 * _rnd.Next(4),            // 15–30 min
            HistoryTypes.Meeting => 60 + 30 * _rnd.Next(3),        // 60–120 min
            _ => 15,
        };

        public Generator(RegardDatabase db, SqliteConnection conn, TimeProvider time, Random rnd)
        {
            _db = db;
            _conn = conn;
            _time = time;
            _rnd = rnd;
            _now = time.GetLocalNow();
        }

        private T Pick<T>(IReadOnlyList<T> list) => list[_rnd.Next(list.Count)];

        private DateTimeOffset At(DateTime local) => new(local, _time.LocalTimeZone.GetUtcOffset(local));

        private string F(DateTimeOffset d) => Iso.Format(d);

        public async Task RunAsync(CancellationToken ct)
        {
            await using var tx = (SqliteTransaction)await _conn.BeginTransactionAsync(ct);
            await CreateContactsAsync(ct);
            await CreateHistoryAsync(ct);
            await CreateActivitiesAsync(ct);
            await CreateNotesAsync();
            await SetLastResultsAsync();
            await CreateSavedSearchesAsync();
            foreach (var id in _contactIds) await ContactSearchIndex.RebuildAsync(_conn, id, ct);
            await tx.CommitAsync(ct);
        }

        private async Task CreateContactsAsync(CancellationToken ct)
        {
            var used = new HashSet<string>();
            for (var i = 0; i < 400; i++)
            {
                string company;
                if (i == 0) company = "Kessler Logistics GmbH";
                else
                    do company = $"{Pick(CompanyNames)} {Pick(Branches)} {Pick(LegalForms)}".Trim(); while (!used.Add(company));
                used.Add(company);

                var city = Pick(DemoNames.Cities);
                var area = city.Area;
                var isCompanyOnly = i % 60 == 29;   // under 2 %: every other contact has a person name
                var roll = _rnd.NextDouble();
                var status = roll < 0.58 ? StatusCodes.Customer : roll < 0.70 ? StatusCodes.Partner : roll < 0.80 ? StatusCodes.Supplier : roll < 0.92 ? StatusCodes.Prospect : StatusCodes.Other;
                // Created over the last 8 years, on a working day; at least 45 days ago so every appointment window lies after it.
                var createdDay = RandomWorkday(_now.DateTime.Date.AddDays(-2920), _now.DateTime.Date.AddDays(-45));
                var created = At(Slot(createdDay, 15));
                _contactCreated.Add(createdDay);

                string? first = null, last = null, salutation = null, title = null, job = null, dept = null;
                var female = false;
                if (!isCompanyOnly)
                {
                    female = _rnd.Next(3) == 0;
                    first = female ? Pick(DemoNames.FirstNamesF) : Pick(DemoNames.FirstNamesM);
                    last = i == 0 ? "Kessler" : Pick(DemoNames.LastNames);
                    salutation = Loc.Get(female ? "Demo.Salutation.Female" : "Demo.Salutation.Male");
                    if (_rnd.Next(12) == 0) title = "Dr.";
                    job = JobTitle(Pick(JobTitles), female);
                    dept = Pick(Departments);
                }

                var id = await _conn.InsertAsync("""
                    INSERT INTO contact(kind,salutation,title,first_name,last_name,company,job_title,department,status_code,created_at,updated_at)
                    VALUES(@k,@sal,@t,@f,@l,@c,@j,@d,@s,@now,@now)
                    """, ("k", isCompanyOnly ? ContactKinds.Company : ContactKinds.Person), ("sal", salutation), ("t", title), ("f", first),
                    ("l", last), ("c", company), ("j", job), ("d", dept), ("s", status), ("now", F(created)));
                _contactIds.Add(id);
                _contacts.Add((id, company));

                await _conn.ExecAsync("INSERT INTO address(contact_id,kind,street,zip,city,country) VALUES(@c,@k,@s,@z,@ci,@co)",
                    ("c", id), ("k", AddressKinds.Business), ("s", $"{Pick(DemoNames.Streets)} {_rnd.Next(1, 60)}"), ("z", city.Zip), ("ci", city.City), ("co", Loc.Get("Demo.Country")));
                if (_rnd.Next(10) == 0)
                    await _conn.ExecAsync("INSERT INTO address(contact_id,kind,street,zip,city,country) VALUES(@c,@k,@s,@z,@ci,@co)",
                        ("c", id), ("k", AddressKinds.Invoice), ("s", $"PO Box {_rnd.Next(100, 999)}"), ("z", city.Zip), ("ci", city.City), ("co", Loc.Get("Demo.Country")));

                var phoneCount = 1 + _rnd.Next(3);
                var ext = _rnd.Next(100, 990);
                await AddPhoneAsync(id, PhoneKinds.Business, $"{area} 555-{ext}");
                if (phoneCount >= 2) await AddPhoneAsync(id, PhoneKinds.Mobile, $"{Pick(new[] { "0151", "0160", "0170", "0171", "0172", "0175" })} 555{_rnd.Next(1000, 9999)}");
                if (phoneCount >= 3) await AddPhoneAsync(id, PhoneKinds.Fax, $"{area} 555-{ext + 1}");

                var slug = Slug(last ?? company.Split(' ')[0]);
                var mailFirst = first != null ? first[..1].ToLowerInvariant() : "info";
                if (_rnd.Next(10) < 8)
                    await AddEmailAsync(id, $"{mailFirst}.{slug}{(i % 5 == 0 ? i.ToString() : "")}@example.{(_rnd.Next(2) == 0 ? "com" : "org")}");
                if (_rnd.Next(10) == 0)
                    await AddEmailAsync(id, $"office.{Slug(company.Split(' ')[0])}{i}@example.org");

                var personCount = isCompanyOnly ? 1 + _rnd.Next(2) : (_rnd.Next(6) == 0 ? 1 : 0);
                for (var p = 0; p < personCount; p++)
                {
                    var pf = _rnd.Next(2) == 0;
                    var pn = $"{(pf ? Pick(DemoNames.FirstNamesF) : Pick(DemoNames.FirstNamesM))} {Pick(DemoNames.LastNames)}";
                    await _conn.ExecAsync("INSERT INTO contact_person(contact_id,name,job_title,phone,email,note) VALUES(@c,@n,@j,@p,@e,@no)",
                        ("c", id), ("n", pn), ("j", JobTitle(Pick(JobTitles), pf)), ("p", $"{area} 555-{_rnd.Next(100, 990)}"),
                        ("e", $"{Slug(pn.Split(' ')[1])}{p}.{i}@example.com"), ("no", p == 0 && _rnd.Next(3) == 0 ? Loc.Get("Demo.PersonNote") : null));
                }

                var tagCount = 1 + _rnd.Next(3);
                var tags = new HashSet<string> { Pick(PrimaryTags) };
                for (var t = 1; t < tagCount; t++) tags.Add(_rnd.Next(2) == 0 ? Pick(PrimaryTags) : Pick(InterestTags));
                foreach (var tag in tags)
                {
                    await _conn.ExecAsync("INSERT OR IGNORE INTO tag(name) VALUES(@n)", ("n", tag));
                    await _conn.ExecAsync("INSERT INTO contact_tag(contact_id,tag_id) SELECT @c, id FROM tag WHERE name=@n", ("c", id), ("n", tag));
                }
            }
            await MakeDuplicatesAsync();
            ct.ThrowIfCancellationRequested();
        }

        /// <summary>
        /// Turns four contacts into plausible second entries of other contacts, so that Data quality › Duplicates is not empty in the demo.
        /// The numbers of contacts and of everything else stay as they are; each group has exactly two contacts:
        /// A) the same person entered twice (same company, address, email), B) the same person typed from a business card (first name only as an
        /// initial, same phone), C) a company entered twice in two spellings, D) the same person again with another email.
        /// </summary>
        private async Task MakeDuplicatesAsync()
        {
            foreach (var (source, copy, variant) in new[] { (40, 211, 'A'), (90, 305, 'B'), (29, 89, 'C'), (150, 333, 'D') })
            {
                var s = _contactIds[source];
                var d = _contactIds[copy];
                string? kind, salutation, title, first, last, company, job, dept;
                await using (var cmd = _conn.Cmd("SELECT kind,salutation,title,first_name,last_name,company,job_title,department FROM contact WHERE id=@id", ("id", s)))
                await using (var r = await cmd.ExecuteReaderAsync())
                {
                    await r.ReadAsync();
                    (kind, salutation, title, first, last, company, job, dept) = (r.Str(0), r.Str(1), r.Str(2), r.Str(3), r.Str(4), r.Str(5), r.Str(6), r.Str(7));
                }
                string? street = null, zip = null, city = null;
                await using (var cmd = _conn.Cmd("SELECT street,zip,city FROM address WHERE contact_id=@id ORDER BY id LIMIT 1", ("id", s)))
                await using (var r = await cmd.ExecuteReaderAsync())
                {
                    await r.ReadAsync();
                    (street, zip, city) = (r.Str(0), r.Str(1), r.Str(2));
                }
                var phone = await _conn.CountAsync("SELECT COUNT(*) FROM phone WHERE contact_id=@id", ("id", s)) > 0
                    ? await ScalarTextAsync("SELECT number FROM phone WHERE contact_id=@id ORDER BY id LIMIT 1", s) : null;
                var email = await ScalarTextAsync("SELECT address FROM email WHERE contact_id=@id ORDER BY id LIMIT 1", s)
                    ?? $"{(first is { Length: > 0 } ? first[..1].ToLowerInvariant() : "info")}.{Slug(last ?? (company ?? "demo").Split(' ')[0])}@example.com";

                switch (variant)
                {
                    case 'A':
                        await _conn.ExecAsync("UPDATE contact SET kind=@k,salutation=@sal,title=@t,first_name=@f,last_name=@l,company=@c,job_title=@j,department=@d WHERE id=@id",
                            ("k", kind), ("sal", salutation), ("t", title), ("f", first), ("l", last), ("c", company), ("j", job), ("d", dept), ("id", d));
                        await _conn.ExecAsync("UPDATE address SET street=@s,zip=@z,city=@ci WHERE contact_id=@id AND kind=@k", ("s", street), ("z", zip), ("ci", city), ("id", d), ("k", AddressKinds.Business));
                        await EnsureEmailAsync(s, email);
                        await EnsureEmailAsync(d, email);
                        break;
                    case 'B':
                        await _conn.ExecAsync("UPDATE contact SET kind=@k,salutation=@sal,title=NULL,first_name=@f,last_name=@l,company=@c WHERE id=@id",
                            ("k", ContactKinds.Person), ("sal", salutation), ("f", first is { Length: > 0 } ? first[..1] + "." : null), ("l", last), ("c", company), ("id", d));
                        await _conn.ExecAsync("UPDATE address SET zip=@z,city=@ci WHERE contact_id=@id AND kind=@k", ("z", zip), ("ci", city), ("id", d), ("k", AddressKinds.Business));
                        if (phone != null)
                            await _conn.ExecAsync("UPDATE phone SET number=@n,normalized=@nn WHERE id=(SELECT MIN(id) FROM phone WHERE contact_id=@id)",
                                ("n", phone), ("nn", TextFold.NormalizePhone(phone)), ("id", d));
                        break;
                    case 'C':
                        // the same company without the legal form, in capitals: two spellings of one company at the same ZIP code
                        await _conn.ExecAsync("UPDATE contact SET company=@c WHERE id=@id", ("c", string.Join(' ', (company ?? "").Split(' ').Take(2)).ToUpperInvariant()), ("id", d));
                        await _conn.ExecAsync("UPDATE address SET zip=@z,city=@ci WHERE contact_id=@id AND kind=@k", ("z", zip), ("ci", city), ("id", d), ("k", AddressKinds.Business));
                        break;
                    default:
                        await _conn.ExecAsync("UPDATE contact SET kind=@k,salutation=@sal,first_name=@f,last_name=@l,company=@c WHERE id=@id",
                            ("k", ContactKinds.Person), ("sal", salutation), ("f", first), ("l", last), ("c", company), ("id", d));
                        await _conn.ExecAsync("UPDATE address SET zip=@z,city=@ci WHERE contact_id=@id AND kind=@k", ("z", zip), ("ci", city), ("id", d), ("k", AddressKinds.Business));
                        break;
                }
            }
        }

        private async Task<string?> ScalarTextAsync(string sql, long id)
        {
            await using var cmd = _conn.Cmd(sql, ("id", id));
            var v = await cmd.ExecuteScalarAsync();
            return v is null or DBNull ? null : Convert.ToString(v);
        }

        private async Task EnsureEmailAsync(long id, string address)
        {
            if (await _conn.CountAsync("SELECT COUNT(*) FROM email WHERE contact_id=@id AND address=@a", ("id", id), ("a", address)) == 0)
                await AddEmailAsync(id, address);
        }

        private async Task AddPhoneAsync(long id, string kind, string number) =>
            await _conn.ExecAsync("INSERT INTO phone(contact_id,kind,number,normalized) VALUES(@c,@k,@n,@nn)",
                ("c", id), ("k", kind), ("n", number), ("nn", TextFold.NormalizePhone(number)));

        private async Task AddEmailAsync(long id, string address) =>
            await _conn.ExecAsync("INSERT INTO email(contact_id,kind,address) VALUES(@c,@k,@a)", ("c", id), ("k", EmailKinds.Business), ("a", address));

        private static string Slug(string s) =>
            new(TextFold.Expand(s.ToLowerInvariant()).Where(c => c is >= 'a' and <= 'z').ToArray());

        private async Task CreateHistoryAsync(CancellationToken ct)
        {
            const int total = 2450;
            for (var i = 0; i < total; i++)
            {
                // Square the random number so some contacts have long histories and others few.
                var idx = (int)(Math.Pow(_rnd.NextDouble(), 1.6) * _contactIds.Count);
                var roll = _rnd.NextDouble();
                var type =
                    roll < 0.35 ? HistoryTypes.Call :
                    roll < 0.60 ? HistoryTypes.Email :
                    roll < 0.72 ? HistoryTypes.Meeting :
                    roll < 0.80 ? HistoryTypes.Letter :
                    roll < 0.92 ? HistoryTypes.Note :
                    roll < 0.97 ? HistoryTypes.Task :
                    HistoryTypes.Other;
                // Never older than the contact itself and never older than five years; working days only.
                var lo = _contactCreated[idx] > _now.DateTime.Date.AddDays(-1825) ? _contactCreated[idx] : _now.DateTime.Date.AddDays(-1825);
                var day = RandomWorkday(lo, _now.DateTime.Date.AddDays(-1));
                var when = At(Slot(day, Duration(type)));
                var topic = PickTopic(DemoContent.ForType(type));
                var subject = SubjectOf(topic, _contacts[idx].Company);
                var id = await _conn.InsertAsync("""
                    INSERT INTO history(contact_id,type,occurred_at,subject,details,created_at) VALUES(@c,@t,@o,@s,@d,@o)
                    """, ("c", _contactIds[idx]), ("t", type), ("o", F(when)), ("s", subject), ("d", _rnd.Next(4) == 0 ? null : Pick(topic.Details)));
                if (topic.Attachment != DemoAttachment.None && type is HistoryTypes.Letter or HistoryTypes.Email or HistoryTypes.Meeting)
                    _attachCandidates.Add((OwnerTypes.History, id, topic.Attachment, subject));
            }
            ct.ThrowIfCancellationRequested();
        }

        private async Task CreateActivitiesAsync(CancellationToken ct)
        {
            const int count = 60;
            var openActivities = new List<(long Id, DemoAttachment Kind, string Subject)>();
            for (var i = 0; i < count; i++)
            {
                // Evenly spread from 28 days ago to about 8 weeks ahead, with a little jitter; moved to the next working day.
                var dayOffset = -28 + 84.0 * i / count + (_rnd.NextDouble() - 0.5) * 0.8;
                var day = NextWorkday(_now.DateTime.Date.AddDays(Math.Round(dayOffset)));
                var roll = _rnd.NextDouble();
                var type = roll < 0.4 ? ActivityTypes.Task : roll < 0.7 ? ActivityTypes.Call : ActivityTypes.Meeting;
                var allDay = type == ActivityTypes.Task && _rnd.Next(10) == 0;
                var historyType = type == ActivityTypes.Call ? HistoryTypes.Call : type == ActivityTypes.Meeting ? HistoryTypes.Meeting : HistoryTypes.Task;
                var duration = type == ActivityTypes.Task ? 30 : Duration(historyType);
                // All-day: 00:00 of the day to 00:00 of the next day (exclusive end), built from wall-clock dates.
                var start = allDay ? At(day) : At(Slot(day, duration));
                var end = allDay ? At(day.AddDays(1)) : start.AddMinutes(duration);
                var priority = _rnd.NextDouble() < 0.7 ? Priorities.Normal : _rnd.Next(3) == 0 ? Priorities.Low : Priorities.High;
                var contact = _contacts[_rnd.Next(_contacts.Count)];
                var topic = PickTopic(DemoContent.ForType(historyType));
                var subject = SubjectOf(topic, contact.Company);
                // created_at never lies after the start or after "now".
                var createdAt = start.AddDays(-7);
                if (createdAt > _now) createdAt = _now;

                var activityId = await _conn.InsertAsync("""
                    INSERT INTO activity(type,subject,details,location,start,"end",all_day,priority,created_at,updated_at)
                    VALUES(@t,@s,@d,@l,@st,@en,@a,@p,@now,@now)
                    """, ("t", type), ("s", subject), ("d", _rnd.Next(3) == 0 ? Pick(DemoContent.PlanNotes) : null),
                    ("l", type == ActivityTypes.Meeting ? contact.Company : null), ("st", F(start)), ("en", F(end)),
                    ("a", allDay ? 1 : 0), ("p", priority), ("now", F(createdAt)));
                var contactIds = new List<long> { contact.Id };
                if (_rnd.Next(8) == 0)
                {
                    var second = _contacts[_rnd.Next(_contacts.Count)].Id;
                    if (second != contact.Id) contactIds.Add(second);
                }
                foreach (var c in contactIds)
                    await _conn.ExecAsync("INSERT INTO activity_contact(activity_id,contact_id) VALUES(@a,@c)", ("a", activityId), ("c", c));

                // Past activities are mostly done (history entry per contact like CompleteAsync); some stay open and overdue.
                var isPast = start < _now.AddDays(-2);
                if (isPast && _rnd.NextDouble() < 0.65)
                {
                    var result = Pick(topic.Details);
                    var doneAt = end;
                    await _conn.ExecAsync("UPDATE activity SET done_at=@d, result=@r, updated_at=@d WHERE id=@id",
                        ("d", F(doneAt)), ("r", result), ("id", activityId));
                    // The history entry carries the time of the appointment itself (inside the working hours), done_at is its end.
                    var historyAt = allDay ? At(Slot(day, 15)) : start;
                    foreach (var c in contactIds)
                    {
                        await _conn.InsertAsync("""
                            INSERT INTO history(contact_id,type,occurred_at,subject,details,activity_id,created_at) VALUES(@c,@t,@o,@s,@d,@a,@o)
                            """, ("c", c), ("t", historyType), ("o", F(historyAt)), ("s", subject), ("d", result), ("a", activityId));
                    }
                }
                else if (type == ActivityTypes.Meeting && topic.Attachment != DemoAttachment.None)
                    openActivities.Add((activityId, topic.Attachment, subject));
            }

            // About 30 attachments, only on letters, emails and meetings whose subject is an offer or a calculation.
            var attachmentCount = 0;
            foreach (var (aid, kind, subject) in openActivities.OrderBy(_ => _rnd.Next()).Take(8))
                await AddAttachmentAsync(OwnerTypes.Activity, aid, kind, subject, attachmentCount++);
            foreach (var (owner, hid, kind, subject) in _attachCandidates.OrderBy(_ => _rnd.Next()).Take(30 - attachmentCount))
                await AddAttachmentAsync(owner, hid, kind, subject, attachmentCount++);
            ct.ThrowIfCancellationRequested();
        }

        /// <summary>Attaches the file that belongs to the subject: offer PDF "Quote Q-n.pdf" or calculation "Calculation Q-n.xlsx" (same number as the subject).</summary>
        private async Task AddAttachmentAsync(string ownerType, long ownerId, DemoAttachment kind, string subject, int n)
        {
            var offer = System.Text.RegularExpressions.Regex.Match(subject, System.Text.RegularExpressions.Regex.Escape(DemoContent.QuotePrefix) + @"(\d+)").Groups[1].Value;
            var number = DemoContent.QuotePrefix + offer;
            string fileName, storedName;
            byte[] content;
            if (kind == DemoAttachment.OfferPdf)
            {
                fileName = Loc.Format("Demo.File.Offer", number);
                content = BuildPdf(Loc.Format("Demo.File.OfferTitle", number));
            }
            else
            {
                fileName = Loc.Format("Demo.File.Calculation", number);
                content = BuildXlsx(number);
            }
            storedName = Guid.NewGuid().ToString("N") + Path.GetExtension(fileName);
            Directory.CreateDirectory(_db.AttachmentsDir);
            await File.WriteAllBytesAsync(Path.Combine(_db.AttachmentsDir, storedName), content);
            await _conn.ExecAsync("""
                INSERT INTO attachment(owner_type,owner_id,file_name,stored_name,size,sha256,created_at) VALUES(@t,@o,@f,@s,@z,@h,@n)
                """, ("t", ownerType), ("o", ownerId), ("f", fileName), ("s", storedName), ("z", content.LongLength),
                ("h", Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant()), ("n", F(_now)));
        }

        private async Task CreateNotesAsync()
        {
            for (var i = 0; i < 120; i++)
            {
                // After the contact was created, on a working day.
                var idx = _rnd.Next(_contactIds.Count);
                var lo = _contactCreated[idx] > _now.DateTime.Date.AddDays(-900) ? _contactCreated[idx] : _now.DateTime.Date.AddDays(-900);
                var when = At(Slot(RandomWorkday(lo, _now.DateTime.Date.AddDays(-1)), 15));
                await _conn.ExecAsync("INSERT INTO note(contact_id,text,created_at,updated_at) VALUES(@c,@t,@n,@n)",
                    ("c", _contactIds[idx]), ("t", Pick(NoteTexts)), ("n", F(when)));
            }
        }

        /// <summary>last_result = details of the latest history entry that has details (completed appointments write their result there).</summary>
        private async Task SetLastResultsAsync() =>
            await _conn.ExecAsync("""
                UPDATE contact SET last_result = (
                    SELECT h.details FROM history h
                    WHERE h.contact_id = contact.id AND h.details IS NOT NULL
                    ORDER BY h.occurred_at DESC, h.id DESC LIMIT 1)
                """);

        private async Task CreateSavedSearchesAsync()
        {
            var searches = new (string Name, ContactQuery Query)[]
            {
                (Loc.Get("Demo.Search.Prospects"), new ContactQuery { StatusCodes = { StatusCodes.Prospect } }),
                (Loc.Get("Demo.Search.Zip"), new ContactQuery { Conditions = { new ContactCondition(ContactField.Plz, ConditionOperator.BeginsWith, "777") } }),
                (Loc.Get("Demo.Search.KeyAccount"), new ContactQuery
                {
                    StatusCodes = { StatusCodes.Customer },
                    Conditions = { new ContactCondition(ContactField.Schlagwort, ConditionOperator.Equals, PrimaryTags[0]) },
                }),
            };
            foreach (var (name, query) in searches)
                await _conn.ExecAsync("INSERT INTO saved_search(name,filter_json) VALUES(@n,@j)", ("n", name), ("j", ContactQuerySerializer.ToJson(query)));
        }

        /// <summary>A tiny valid one-page PDF with a single line of text.</summary>
        private static byte[] BuildPdf(string text)
        {
            var content = $"BT /F1 18 Tf 72 760 Td ({text.Replace("(", "\\(").Replace(")", "\\)")}) Tj ET";
            var objects = new[]
            {
                "<< /Type /Catalog /Pages 2 0 R >>",
                "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
                $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
                "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            };
            var sb = new StringBuilder("%PDF-1.4\n");
            var offsets = new List<int>();
            for (var i = 0; i < objects.Length; i++)
            {
                offsets.Add(sb.Length);
                sb.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
            }
            var xref = sb.Length;
            sb.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
            foreach (var o in offsets) sb.Append($"{o:D10} 00000 n \n");
            sb.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
            return Encoding.ASCII.GetBytes(sb.ToString());
        }

        private byte[] BuildXlsx(string number)
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add(Loc.Get("Demo.Calc.Sheet"));
            var header = DemoContent.Items("Demo.Calc.Header", ';');
            ws.Cell(1, 1).Value = header[0];
            ws.Cell(1, 2).Value = header[1];
            ws.Cell(1, 3).Value = Loc.Format("Demo.File.CalculationTitle", number);
            ws.Row(1).Style.Font.Bold = true;
            var rows = DemoContent.Items("Demo.Calc.Rows", ';');
            for (var i = 0; i < rows.Length; i++)
            {
                ws.Cell(i + 2, 1).Value = rows[i];
                ws.Cell(i + 2, 2).Value = 1 + _rnd.Next(3);
            }
            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }
    }
}
