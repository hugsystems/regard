using Microsoft.Win32;
using Regard.Updates;

namespace Regard.Updates.Tests;

/// <summary>A key below HKCU\Software that stands for HKCU; removed again.</summary>
internal sealed class FakeUserRoot : IDisposable
{
    public string Path { get; } = @"Software\RegardTest_" + Guid.NewGuid().ToString("N");
    public RegistryKey Root { get; }
    public FakeUserRoot() => Root = Registry.CurrentUser.CreateSubKey(Path)!;
    public void Dispose() { Root.Dispose(); Registry.CurrentUser.DeleteSubKeyTree(Path, false); }
}

internal sealed class FakeStopper : IProcessStopper
{
    public List<string> Folders { get; } = [];
    public int StopRegardUnder(string folder) { Folders.Add(folder); return 1; }
}

public sealed class InstallHooksTests : IDisposable
{
    private readonly FakeUserRoot _reg = new();
    private readonly string _base = Path.Combine(Path.GetTempPath(), "regard-hooks-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FakeStopper _stopper = new();
    private readonly List<string> _log = [];
    private int _broadcasts;

    public InstallHooksTests() => Directory.CreateDirectory(_base);

    public void Dispose()
    {
        _reg.Dispose();
        try { Directory.Delete(_base, true); } catch (IOException) { }
    }

    private InstallLayout Layout() => InstallLayout.FromBaseDirectory(Path.Combine(_base, "Regard.App", "current"));
    private InstallHooks Hooks() => new(_reg.Root, _stopper, Layout(), () => _broadcasts++, _log.Add);

    [Fact]
    public void Layout_uses_the_stable_current_folder_and_the_two_program_names()
    {
        var l = Layout();
        Assert.EndsWith(Path.Combine("Regard.App", "current"), l.CurrentDir);
        Assert.Equal(Path.Combine(_base, "Regard.App"), l.RootDir);
        Assert.Equal(Path.Combine(l.CurrentDir, "Regard.exe"), l.AppExe);
        Assert.Equal(Path.Combine(l.CurrentDir, "Regard.com"), l.CliExe);
    }

    [Fact]
    public void Pack_id_is_not_the_data_folder_name()
    {
        // The data folder is %LOCALAPPDATA%\Regard; the uninstaller deletes the whole install folder %LOCALAPPDATA%\<pack id>.
        Assert.False(string.Equals("Regard", InstallLayout.PackId, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task After_install_adds_the_current_folder_to_the_user_path_once()
    {
        _reg.Root.CreateSubKey("Environment")!.SetValue("Path", @"C:\Tools;%USERPROFILE%\bin", RegistryValueKind.ExpandString);

        await Hooks().AfterInstallOrUpdateAsync("1.0.0");
        await Hooks().AfterInstallOrUpdateAsync("1.0.1");   // an update runs the hook again

        var path = UserEnvironment.ReadPath(_reg.Root);
        Assert.Equal(@"C:\Tools;%USERPROFILE%\bin;" + Layout().CurrentDir, path);   // %VARIABLES% stay unexpanded, one entry only
        Assert.Equal(2, _broadcasts);
        using var env = _reg.Root.OpenSubKey("Environment")!;
        Assert.Equal(RegistryValueKind.ExpandString, env.GetValueKind("Path"));
    }

    [Fact]
    public async Task After_install_creates_the_path_value_when_there_is_none()
    {
        await Hooks().AfterInstallOrUpdateAsync("1.0.0");
        Assert.Equal(Layout().CurrentDir, UserEnvironment.ReadPath(_reg.Root));
    }

    [Fact]
    public async Task Before_uninstall_removes_only_our_path_entry_stops_processes_and_keeps_user_data()
    {
        var data = Path.Combine(_base, "Regard");   // the data folder next to the install root
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "regard.db"), "data");
        _reg.Root.CreateSubKey("Environment")!.SetValue("Path", @"C:\Tools;" + Layout().CurrentDir + @"\;C:\More", RegistryValueKind.ExpandString);

        await Hooks().BeforeUninstallAsync();

        Assert.Equal(@"C:\Tools;C:\More", UserEnvironment.ReadPath(_reg.Root));
        Assert.Equal([Layout().RootDir], _stopper.Folders);
        Assert.True(File.Exists(Path.Combine(data, "regard.db")));   // the hook never deletes data
        Assert.Contains(_log, l => l.Contains("kept", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(@"C:\a;C:\b", @"C:\b\", @"C:\a;C:\b")]            // case/slash-insensitive, no duplicate
    [InlineData(@"C:\a", @"c:\NEW", @"C:\a;c:\NEW")]
    [InlineData(@"", @"C:\x", @"C:\x")]
    public void AddFolder_is_idempotent(string path, string folder, string expected) =>
        Assert.Equal(expected, UserEnvironment.AddFolder(path, folder));

    [Theory]
    [InlineData(@"C:\a;C:\App\current;C:\b", @"C:\app\CURRENT\", @"C:\a;C:\b")]
    [InlineData(@"C:\a", @"C:\zzz", @"C:\a")]
    public void RemoveFolder_removes_only_that_folder(string path, string folder, string expected) =>
        Assert.Equal(expected, UserEnvironment.RemoveFolder(path, folder));

    [Fact]
    public void An_isolated_run_without_a_test_key_does_nothing()
    {
        var old = Environment.GetEnvironmentVariable(InstallHooks.DataDirEnvironmentVariable);
        var oldRoot = Environment.GetEnvironmentVariable(InstallHooks.TestRootEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(InstallHooks.DataDirEnvironmentVariable, Path.Combine(_base, "scratch-data"));
            Environment.SetEnvironmentVariable(InstallHooks.TestRootEnvironmentVariable, null);
            Assert.Null(InstallHooks.CreateForCurrentProcess(_ => { }));
            // a key outside the test prefix is refused as well: never the real registry
            Environment.SetEnvironmentVariable(InstallHooks.TestRootEnvironmentVariable, @"Software\Microsoft");
            Assert.Null(InstallHooks.CreateForCurrentProcess(_ => { }));
        }
        finally
        {
            Environment.SetEnvironmentVariable(InstallHooks.DataDirEnvironmentVariable, old);
            Environment.SetEnvironmentVariable(InstallHooks.TestRootEnvironmentVariable, oldRoot);
        }
    }
}
