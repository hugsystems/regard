using Regard.App.Helpers;
using Regard.Core;
using Regard.Core.Models;
using Regard.Core.Services;

namespace Regard.App.ViewModels;

/// <summary>Display model of an appointment or task: the Core activity plus the texts the views show.</summary>
public sealed class ActivityRow
{
    public ActivityRow(Activity activity, IReadOnlyDictionary<long, ContactLabel> labels)
    {
        Activity = activity;
        Contacts = activity.ContactIds.Where(labels.ContainsKey).Select(id => labels[id]).ToList();
    }

    public Activity Activity { get; }
    public IReadOnlyList<ContactLabel> Contacts { get; }

    public long Id => Activity.Id;
    public string Type => Activity.Type;
    public string Subject => Activity.Subject;
    public string Priority => Activity.Priority;
    /// <summary>The words for the type and the priority in the current language (the keys are stored).</summary>
    public string TypeText => Labels.ActivityType(Type);
    public string PriorityText => Labels.Priority(Priority);
    public string Location => Activity.Location ?? "";
    public string Details => Activity.Details ?? "";
    public string Result => Activity.Result ?? "";
    public bool IsDone => Activity.IsDone;
    public bool AllDay => Activity.AllDay;

    /// <summary>Wall-clock start and end as stored (local time with offset).</summary>
    public DateTime Start => Activity.Start.DateTime;
    public DateTime? End => Activity.End?.DateTime;

    public string Glyph => ActivityText.ActivityGlyph(Type);
    public string Color => ActivityText.ActivityColor(Type);
    public double ItemOpacity => IsDone ? 0.6 : 1;
    public bool HasResult => Result.Length > 0;
    public bool HasPriorityBadge => Priority != Priorities.Normal;
    public bool HasContacts => Contacts.Count > 0;

    public string ContactText => string.Join("; ", Contacts.Select(c => c.Text));
    public string TimeText => AllDay ? L10n.Get("Ui.AllDay") : Start.ToString("t", L10n.Culture);
    public string DateText => L10n.WeekdayDate(Start);
    public string DateTimeText => AllDay ? DateText : DateText + ", " + TimeText;

    /// <summary>Contact and location on one line (items in compact lists).</summary>
    public string SubtitleText => string.Join(" · ", new[] { ContactText, LocationNotInContacts }.Where(s => s.Length > 0));

    /// <summary>The location unless it is the name of a contact's company (then the contact text shows it already: "Müller (Quorin) · Quorin").</summary>
    private string LocationNotInContacts =>
        Location.Length > 0 && Contacts.Any(c => string.Equals(c.Company, Location, StringComparison.OrdinalIgnoreCase)
            || c.Text.Contains(Location, StringComparison.OrdinalIgnoreCase)) ? "" : Location;
    public bool HasSubtitle => SubtitleText.Length > 0;

    /// <summary>Last calendar day the item touches (an end at exactly 00:00 belongs to the previous day): the Core rule, <see cref="Regard.Core.AllDay.LastDay"/>.</summary>
    public DateTime LastDay => Regard.Core.AllDay.LastDay(Activity.Start, Activity.End).ToDateTime(TimeOnly.MinValue);

    public bool CoversDay(DateTime day) => Start.Date <= day.Date && day.Date <= LastDay;

    /// <summary>Open and in the past: shown with a warning icon and the word "überfällig", never by color alone.</summary>
    public bool IsOverdueAt(DateTime now) => !IsDone && (End ?? Start) < now;

    /// <summary>"10:00–11:00, Besprechung, Angebot AG-…, Firma X, überfällig": what a screen reader says for a calendar chip.</summary>
    public string AutomationName(DateTime now)
    {
        var time = AllDay ? L10n.Get("Ui.AllDay") : Start.ToString("t", L10n.Culture)
            + (End is { } e && e > Start ? "–" + e.ToString("t", L10n.Culture) : "");
        var parts = new List<string> { time, TypeText, Subject };
        if (ContactText.Length > 0) parts.Add(ContactText);
        if (Location.Length > 0) parts.Add(Location);
        if (IsDone) parts.Add(L10n.Get("Ui.Done"));
        else if (IsOverdueAt(now)) parts.Add(L10n.Get("Ui.Overdue"));
        return string.Join(", ", parts);
    }

    public string TooltipText
    {
        get
        {
            var lines = new List<string> { Subject, DateTimeText };
            if (ContactText.Length > 0) lines.Add(ContactText);
            if (Location.Length > 0) lines.Add(Location);
            if (HasResult) lines.Add(Result);
            return string.Join("\n", lines);
        }
    }

    /// <summary>Builds rows for a list of activities with one query for all contact names.</summary>
    public static async Task<List<ActivityRow>> BuildAsync(IEnumerable<Activity> activities, ContactFileService lookup, CancellationToken ct = default)
    {
        var list = activities.ToList();
        var labels = await lookup.GetLabelsAsync(list.SelectMany(a => a.ContactIds), ct);
        return list.Select(a => new ActivityRow(a, labels)).ToList();
    }
}
