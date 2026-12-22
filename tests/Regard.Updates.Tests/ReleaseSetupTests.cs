using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Regard.Updates;

namespace Regard.Updates.Tests;

/// <summary>Guards that keep the repository files consistent: the release workflow, the package versions, the public export.</summary>
public sealed class ReleaseSetupTests
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string Text(string relative)
    {
        var path = Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(path), relative + " is missing");
        return File.ReadAllText(path);
    }

    [Fact]
    public void The_release_workflow_pins_vpk_to_the_velopack_package_version()
    {
        var props = Text("Directory.Packages.props");
        var package = Regex.Match(props, "PackageVersion Include=\"Velopack\" Version=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(package);
        var workflow = Text(".github/workflows/release.yml");
        Assert.Equal(package, Regex.Match(workflow, @"VPK_VERSION:\s*(\S+)").Groups[1].Value);
    }

    [Fact]
    public void Both_scripts_and_the_workflow_pack_with_the_pack_id_of_the_install_layout()
    {
        // The pack command exists once, in tools/pack-release.ps1; the workflow and tools/local-release-test.ps1 both call it.
        var pack = Text("tools/pack-release.ps1");
        Assert.Contains($"[string] $PackId = '{InstallLayout.PackId}'", pack);
        Assert.Contains("--packId $PackId", pack);
        Assert.Contains($"$PackId = '{InstallLayout.PackId}'", Text("tools/local-release-test.ps1"));
        foreach (var text in new[] { pack, Text(".github/workflows/release.yml"), Text("tools/local-release-test.ps1") })
            Assert.DoesNotMatch(@"--packId\s+Regard(\s|$)", text);   // would install into the data folder and uninstall it
        Assert.Contains("--mainExe Regard.exe", pack);
        Assert.Contains("regard.ico", pack);
        Assert.DoesNotContain("vpk pack", Text(".github/workflows/release.yml"));
    }

    [Fact]
    public void The_repository_is_licensed_as_mit_for_hug_systems_in_english()
    {
        var license = Text("LICENSE");
        Assert.StartsWith("MIT License", license);
        Assert.Contains("Copyright (c) 2026 Hug Systems", license);
    }

    [Fact]
    public void The_first_public_version_is_1_0_0()
    {
        Assert.Matches(@"<Version>1\.0\.0</Version>", Text("Directory.Build.props"));
    }

    [Fact]
    public void Ci_runs_the_locked_test_script_and_the_vulnerability_check()
    {
        var ci = Text(".github/workflows/ci.yml");
        Assert.Contains("test-all.ps1", ci);
        Assert.Contains("-Locked", ci);
        Assert.Contains("--vulnerable --include-transitive", ci);
        Assert.Contains("publish.ps1", ci);
        Assert.Contains("Scripts/test_release_version.py", ci);
        Assert.Contains("Scripts/winget/test_make_manifest.py", ci);
        Assert.Contains("pull_request:", ci);
    }

    [Fact]
    public void Every_merged_pull_request_on_main_is_a_release_and_the_version_comes_from_the_script()
    {
        var workflow = Text(".github/workflows/release.yml");
        Assert.Matches(@"(?m)^on:\s*\n\s+push:\s*\n\s+branches: \[main\]", workflow);
        Assert.Contains("workflow_dispatch:", workflow);
        Assert.DoesNotContain("tags:", workflow);                       // no tag trigger any more
        Assert.Contains("merge_commit_sha", workflow);                  // the gate: the commit is the merge commit of a merged PR
        Assert.Contains("Scripts/release_version.py", workflow);
        Assert.Contains("release:critical", workflow);
        Assert.Contains("<!-- regard:critical -->", workflow);
        Assert.Contains("-Version \"$VERSION\"", workflow);              // the version goes to tools/publish.ps1
        Assert.DoesNotContain("Directory.Build.props", workflow);        // the props file is only the local default, never compared
        Assert.Contains("git merge-base --is-ancestor", workflow);
        Assert.Contains("Release or draft already exists", workflow);
        Assert.Contains("Tag already exists", workflow);
        Assert.Contains("draft=true", workflow);
        Assert.Contains("make_latest=true", workflow);
        Assert.Contains("-Locked", workflow);
        Assert.Contains("vpk download github", workflow);
        Assert.Contains("tools/pack-release.ps1", workflow);
        Assert.Contains("SIGNPATH_API_TOKEN", workflow);
        Assert.Contains("WINGET_PAT", workflow);
        Assert.Contains("Scripts/winget/make_manifest.py", workflow);
        foreach (var asset in new[] { "Regard-Setup.exe", "Regard-Portable.zip", "Regard-Setup.msi", "SHA256SUMS.txt" })
            Assert.Contains(asset, workflow);
    }

    [Fact]
    public void The_pack_script_is_shared_by_the_workflow_and_the_local_test_and_guards_deltas()
    {
        var pack = Text("tools/pack-release.ps1");
        Assert.Contains("--msi", pack);
        Assert.Contains("--instLocation Either", pack);
        Assert.Contains("--delta", pack);
        Assert.Contains("--packId $PackId", pack);
        Assert.Contains("renamed only in case", pack);
        Assert.Contains("SHA256SUMS.txt", pack);
        Assert.Contains("pack-release.ps1", Text("tools/local-release-test.ps1"));
    }

    [Fact]
    public void Every_action_in_the_workflows_is_pinned_by_commit_sha()
    {
        foreach (var file in new[] { ".github/workflows/ci.yml", ".github/workflows/release.yml" })
        {
            var uses = Regex.Matches(Text(file), @"(?m)^\s*-?\s*uses:\s*(\S+)").Select(m => m.Groups[1].Value).ToList();
            Assert.NotEmpty(uses);
            foreach (var use in uses) Assert.Matches(@"^[\w.-]+/[\w./-]+@[0-9a-f]{40}$", use);
        }
    }

    [Fact]
    public void The_public_ci_runs_no_internal_leak_scan()
    {
        // tools/export-public.ps1 names the internal terms and is not shipped; the public CI must not call it.
        Assert.DoesNotContain("export-public", Text(".github/workflows/ci.yml"));
        Assert.DoesNotContain("export-public", Text(".github/workflows/release.yml"));
    }
}
