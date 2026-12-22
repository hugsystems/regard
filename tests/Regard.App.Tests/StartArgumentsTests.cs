using Regard.App.Helpers;

namespace Regard.App.Tests;

public class StartArgumentsTests
{
    [Fact]
    public void No_arguments_is_the_normal_mode()
    {
        var a = StartArguments.Parse([]);
        Assert.False(a.Demo);
        Assert.False(a.DemoReset);
        Assert.Null(a.Page);
    }

    [Fact]
    public void Dialog_names_the_editor_to_open_for_screenshots()
    {
        Assert.Equal("new-contact", StartArguments.Parse(["--page", "contacts", "--dialog", "New-Contact", "--capture", "x.png"]).Dialog);
        Assert.Null(StartArguments.Parse(["--demo"]).Dialog);
        Assert.Null(StartArguments.Parse(["--dialog"]).Dialog);
    }

    [Fact]
    public void Demo_flag_is_case_insensitive()
    {
        Assert.True(StartArguments.Parse(["--DEMO"]).Demo);
    }

    [Fact]
    public void Demo_reset_implies_demo()
    {
        var a = StartArguments.Parse(["--demo-reset"]);
        Assert.True(a.Demo);
        Assert.True(a.DemoReset);
    }

    [Fact]
    public void Page_takes_the_following_value()
    {
        var a = StartArguments.Parse(["--demo", "--page", "Calendar"]);
        Assert.True(a.Demo);
        Assert.Equal("calendar", a.Page);
    }

    [Fact]
    public void Page_without_value_and_unknown_arguments_are_ignored()
    {
        var a = StartArguments.Parse(["--unknown", "x", "--page"]);
        Assert.Null(a.Page);
        Assert.False(a.Demo);
        Assert.Null(StartArguments.Parse(["--page", "--demo"]).Page);
    }

    [Fact]
    public void Screenshot_options_are_parsed()
    {
        var a = StartArguments.Parse(["--demo", "--select", "2", "--capture", @"C:\t\x.png", "--capture-delay", "1.5"]);
        Assert.Equal(2, a.Select);
        Assert.Equal(@"C:\t\x.png", a.Capture);
        Assert.Equal(1.5, a.CaptureDelay);
        var bad = StartArguments.Parse(["--select", "abc", "--capture-delay", "-3"]);
        Assert.Null(bad.Select);
        Assert.Equal(4, bad.CaptureDelay);
    }

    [Fact]
    public void Instance_key_differs_for_the_demo()
    {
        Assert.NotEqual(InstanceKey.For(true), InstanceKey.For(false));
    }

    // The data location itself (Regard.Core.DataLocation) is tested in Regard.Core.Tests.
}
