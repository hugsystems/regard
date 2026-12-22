using Regard.App.Helpers;
using Regard.App.ViewModels;
using Regard.Core;
using Regard.Core.Backup;
using Regard.Core.Data;
using Regard.Core.Models;
using Regard.Core.Services;

namespace Regard.App.Tests;

public class SettingsViewModelTests
{
    [Fact]
    public async Task Shows_the_data_folder_and_the_demo_flag()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var vm = env.NewSettings(DataLocation.FromDirectory(env.Dir, demo: true), "1.2.3");
        Assert.Equal(env.Dir, vm.DataFolder);
        Assert.True(vm.IsDemo);
        Assert.Equal("Version 1.2.3", vm.VersionText);
        Assert.False(vm.HasMessage);
    }

    [Fact]
    public async Task Backup_create_then_restore_brings_the_data_back()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var id = await env.Contacts.CreateAsync(new Contact { Company = "Sicherungsfirma", LastName = "Muster" });
        var vm = env.NewSettings();
        var zip = env.OutFile("sicherung.zip");

        Assert.True(await vm.CreateBackupAsync(zip));
        Assert.True(File.Exists(zip));
        Assert.Contains(zip, vm.Message);
        Assert.False(vm.MessageIsError);

        // Change the data, then restore: the contact is back and the later one is gone.
        await env.Contacts.DeleteAsync(id);
        var other = await env.Contacts.CreateAsync(new Contact { Company = "Nach der Sicherung" });
        Assert.True(await vm.RestoreBackupAsync(zip));
        Assert.False(vm.MessageIsError);

        var reopened = RegardDatabase.Open(env.Dir);
        var contacts = new ContactService(reopened);
        Assert.NotNull(await contacts.GetAsync(id));
        Assert.Null((await contacts.GetAsync(id))!.DeletedAt);
        Assert.Null(await contacts.GetAsync(other));
    }

    [Fact]
    public async Task Restoring_something_that_is_not_a_backup_fails_with_a_message_and_keeps_the_data()
    {
        using var env = await ContactTestEnv.CreateAsync(demo: false);
        var id = await env.Contacts.CreateAsync(new Contact { Company = "Bleibt" });
        var vm = env.NewSettings();
        var notZip = env.OutFile("kein-backup.zip");
        await File.WriteAllTextAsync(notZip, "das ist keine zip-datei");

        Assert.False(await vm.RestoreBackupAsync(notZip));
        Assert.True(vm.MessageIsError);
        Assert.StartsWith("Die Wiederherstellung ist fehlgeschlagen", vm.Message);
        Assert.NotNull(await env.Contacts.GetAsync(id));
    }

    [Fact]
    public void Restart_keeps_the_mode_but_drops_one_off_options()
    {
        var args = RestartArguments.CarryOver(["--demo-reset", "--page", "settings", "--select", "3", "--capture", "x.png", "--capture-delay", "2"]).ToList();
        Assert.Equal(["--demo", "--page", "settings"], args);
    }
}
