namespace Regard.Core.Tests;

public class ValidationTests
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // these tests check the German texts

    private static readonly DateTimeOffset Start = new(2026, 6, 12, 10, 0, 0, TimeSpan.FromHours(2));

    private static Activity Valid(params long[] contacts) => new()
    {
        Type = ActivityTypes.Meeting, Subject = "Besprechung", Start = Start, End = Start.AddHours(1), ContactIds = contacts.ToList(),
    };

    private static async Task<RegardValidationException> Rejected(Func<Task> action)
    {
        var ex = await Assert.ThrowsAsync<RegardValidationException>(action);
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
        return ex;
    }

    [Fact]
    public async Task A_valid_activity_is_saved()
    {
        using var env = new TestEnv();
        var c = await env.Contacts.CreateAsync(new Contact { LastName = "Kunde" });
        var id = await env.Activities.CreateAsync(Valid(c));
        Assert.Equal(new[] { c }, (await env.Activities.GetAsync(id))!.ContactIds);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Subject_is_required(string subject)
    {
        using var env = new TestEnv();
        var a = Valid();
        a.Subject = subject;
        var ex = await Rejected(() => env.Activities.CreateAsync(a));
        Assert.Equal("Activity.Error.Subject", ex.Key);
        Assert.Contains("Betreff", ex.Message);
        Assert.Empty(await env.Activities.GetTasksAsync(TaskBucket.Open));
    }

    [Fact]
    public async Task End_must_not_be_before_start_but_may_equal_it()
    {
        using var env = new TestEnv();
        var a = Valid();
        a.End = Start.AddMinutes(-1);
        Assert.Equal("Activity.Error.End", (await Rejected(() => env.Activities.CreateAsync(a))).Key);

        a.End = Start;
        await env.Activities.CreateAsync(a);
        a.End = null;
        await env.Activities.CreateAsync(a);
    }

    [Fact]
    public async Task Type_and_priority_must_be_known_values()
    {
        using var env = new TestEnv();
        var a = Valid();
        a.Type = "Party";
        Assert.Equal("Activity.Error.Type", (await Rejected(() => env.Activities.CreateAsync(a))).Key);
        a.Type = ActivityTypes.Call;
        a.Priority = "Dringend";
        Assert.Equal("Activity.Error.Priority", (await Rejected(() => env.Activities.CreateAsync(a))).Key);
        a.Priority = Priorities.High;
        await env.Activities.CreateAsync(a);
    }

    [Fact]
    public async Task Linked_contacts_must_exist_and_not_be_deleted()
    {
        using var env = new TestEnv();
        var live = await env.Contacts.CreateAsync(new Contact { LastName = "Live" });
        var gone = await env.Contacts.CreateAsync(new Contact { LastName = "Gone" });
        await env.Contacts.DeleteAsync(gone);

        var unknown = await Rejected(() => env.Activities.CreateAsync(Valid(live, 9999)));
        Assert.Equal("Activity.Error.Contact", unknown.Key);
        Assert.True(unknown.NotFound);
        Assert.Contains("9999", unknown.Message);
        var deleted = await Rejected(() => env.Activities.CreateAsync(Valid(live, gone)));
        Assert.Equal("Activity.Error.Contact", deleted.Key);
        Assert.Contains(gone.ToString(), deleted.Message);
        Assert.Empty(await env.Activities.GetTasksAsync(TaskBucket.Open)); // nothing half-saved
    }

    [Fact]
    public async Task Update_validates_too_and_keeps_links_that_existed_before()
    {
        using var env = new TestEnv();
        var a1 = await env.Contacts.CreateAsync(new Contact { LastName = "Eins" });
        var a2 = await env.Contacts.CreateAsync(new Contact { LastName = "Zwei" });
        var activity = Valid(a1, a2);
        await env.Activities.CreateAsync(activity);
        await env.Contacts.DeleteAsync(a2); // now in the recycle bin, still linked

        activity.Subject = "Geändert"; // editing an activity whose contact was deleted later is still possible
        await env.Activities.UpdateAsync(activity);
        Assert.Equal("Geändert", (await env.Activities.GetAsync(activity.Id))!.Subject);

        activity.Subject = "";
        Assert.Equal("Activity.Error.Subject", (await Rejected(() => env.Activities.UpdateAsync(activity))).Key);
        activity.Subject = "Ok";
        activity.End = Start.AddDays(-1);
        Assert.Equal("Activity.Error.End", (await Rejected(() => env.Activities.UpdateAsync(activity))).Key);
        activity.End = Start.AddHours(1);

        var third = await env.Contacts.CreateAsync(new Contact { LastName = "Drei" });
        await env.Contacts.DeleteAsync(third);
        activity.ContactIds.Add(third); // a NEW link to a deleted contact is refused
        Assert.Equal("Activity.Error.Contact", (await Rejected(() => env.Activities.UpdateAsync(activity))).Key);
    }

    [Fact]
    public async Task Contact_status_must_exist()
    {
        using var env = new TestEnv();
        var ex = await Rejected(() => env.Contacts.CreateAsync(new Contact { LastName = "X", StatusCode = "NOPE" }));
        Assert.Equal("Contact.Error.Status", ex.Key);
        Assert.Contains("NOPE", ex.Message);

        var id = await env.Contacts.CreateAsync(new Contact { LastName = "X", StatusCode = "CUS" });
        var c = (await env.Contacts.GetAsync(id))!;
        c.StatusCode = "ZZZ";
        Assert.Equal("Contact.Error.Status", (await Rejected(() => env.Contacts.UpdateAsync(c))).Key);
        Assert.Equal("CUS", (await env.Contacts.GetAsync(id))!.StatusCode);

        c.StatusCode = "  "; // blank = no status
        await env.Contacts.UpdateAsync(c);
        Assert.Null((await env.Contacts.GetAsync(id))!.StatusCode);
    }

    [Fact]
    public async Task Contact_needs_a_filled_field_and_a_known_kind()
    {
        using var env = new TestEnv();
        var noName = await Rejected(() => env.Contacts.CreateAsync(new Contact { JobTitle = "Only a title" }));
        Assert.Equal("Contact.Error.Empty", noName.Key);
        Assert.Contains("mindestens ein Feld", noName.Message);
        Assert.Equal("Contact.Error.Kind", (await Rejected(() => env.Contacts.CreateAsync(new Contact { LastName = "X", Kind = "alien" }))).Key);
        await env.Contacts.CreateAsync(new Contact { Company = "Nur Firma", Kind = ContactKinds.Company });
    }

    [Fact]
    public async Task Status_service_validates_code_label_and_color()
    {
        using var env = new TestEnv();
        Assert.Equal("Status.Error.Code", (await Rejected(() => env.Statuses.SaveAsync(new Status { Code = " ", Label = "L", Color = "#112233" }))).Key);
        Assert.Equal("Status.Error.CodeFormat", (await Rejected(() => env.Statuses.SaveAsync(new Status { Code = "A B", Label = "L", Color = "#112233" }))).Key);
        Assert.Equal("Status.Error.CodeFormat", (await Rejected(() => env.Statuses.SaveAsync(new Status { Code = "TOOLONGCODE", Label = "L", Color = "#112233" }))).Key);
        Assert.Equal("Status.Error.Label", (await Rejected(() => env.Statuses.SaveAsync(new Status { Code = "TST", Label = " ", Color = "#112233" }))).Key);
        Assert.Equal("Status.Error.Color", (await Rejected(() => env.Statuses.SaveAsync(new Status { Code = "TST", Label = "L", Color = "rot" }))).Key);

        await env.Statuses.SaveAsync(new Status { Code = "TST", Label = " Test ", Color = "#00838f", Sort = 9 });
        var saved = (await env.Statuses.GetAsync("TST"))!;
        Assert.Equal("Test", saved.Label);
        Assert.Equal("#00838F", saved.Color);
    }

    [Fact]
    public async Task Status_usage_counts_contacts_and_blocks_delete()
    {
        using var env = new TestEnv();
        await env.Contacts.CreateAsync(new Contact { LastName = "A", StatusCode = "CUS" });
        var b = await env.Contacts.CreateAsync(new Contact { LastName = "B", StatusCode = "CUS" });
        await env.Contacts.DeleteAsync(b); // deleted contacts still hold the status (restoring would break otherwise)

        var usage = await env.Statuses.ListWithUsageAsync();
        Assert.Equal(2, usage.Single(u => u.Status.Code == "CUS").ContactCount);
        Assert.False(usage.Single(u => u.Status.Code == "CUS").CanDelete);
        Assert.True(usage.Single(u => u.Status.Code == "PAR").CanDelete);
        await Assert.ThrowsAsync<InvalidOperationException>(() => env.Statuses.DeleteAsync("CUS"));
        await env.Statuses.DeleteAsync("PAR");
        Assert.DoesNotContain(await env.Statuses.ListAsync(), s => s.Code == "PAR");
    }
}
