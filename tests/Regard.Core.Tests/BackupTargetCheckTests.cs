namespace Regard.Core.Tests;

public class BackupTargetCheckTests : IDisposable
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // these tests check the German texts

    private readonly string _root = Path.Combine(Path.GetTempPath(), "regard-target-" + Guid.NewGuid().ToString("N"));
    private string Data => Path.Combine(_root, "data");
    private string Out => Path.Combine(_root, "out");

    public BackupTargetCheckTests()
    {
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(Out);
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private static Func<string, string?> NoEnv => _ => null;

    [Fact]
    public void A_writable_absolute_folder_is_valid_and_the_probe_file_is_removed()
    {
        var r = BackupTargetCheck.Check(Out, Data, getEnv: NoEnv);
        Assert.True(r.IsValid, r.Error);
        Assert.Equal(Out, r.FullPath);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Out));
    }

    [Fact]
    public void A_folder_that_does_not_exist_yet_is_valid_when_its_parent_is_writable_and_it_is_not_created()
    {
        var target = Path.Combine(Out, "neu", "tief");
        var r = BackupTargetCheck.Check(target, Data, getEnv: NoEnv);
        Assert.True(r.IsValid, r.Error);
        Assert.False(Directory.Exists(target));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Out));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_target_is_refused(string target)
    {
        var r = BackupTargetCheck.Check(target, Data, getEnv: NoEnv);
        Assert.False(r.IsValid);
        Assert.Contains("Zielordner", r.Error);
    }

    [Theory]
    [InlineData("sicherungen")]
    [InlineData("..\\sicherungen")]
    [InlineData("D:sicherungen")]
    public void A_relative_path_is_refused(string target)
    {
        var r = BackupTargetCheck.Check(target, Data, getEnv: NoEnv);
        Assert.False(r.IsValid);
        Assert.Contains("vollständiger Pfad", r.Error);
    }

    [Fact]
    public void A_target_inside_the_data_folder_is_refused_also_via_dot_dot()
    {
        foreach (var target in new[] { Path.Combine(Data, "sicherungen"), Path.Combine(Data, "attachments"), Path.Combine(Data, "x", "..", "y"), Data })
        {
            var r = BackupTargetCheck.Check(target, Data, getEnv: NoEnv);
            Assert.False(r.IsValid, target);
            Assert.True(r.InsideDataFolder);
            Assert.Contains("Datenordner", r.Error);
        }
        Assert.True(BackupTargetCheck.Check(Data + "-sibling", Data, getEnv: NoEnv).IsValid);   // same prefix, other folder
    }

    [Fact]
    public void An_unreachable_drive_is_refused_with_a_sentence_about_the_drive()
    {
        var missing = Enumerable.Range('Q', 9).Select(c => (char)c + ":\\").FirstOrDefault(d => !Directory.Exists(d));
        if (missing == null) return;   // every letter is taken on this machine
        var r = BackupTargetCheck.Check(missing + "regard", Data, getEnv: NoEnv);
        Assert.False(r.IsValid);
        Assert.Contains("nicht erreichbar", r.Error);
    }

    [Fact]
    public void A_file_in_place_of_the_folder_is_refused()
    {
        var file = Path.Combine(Out, "datei.txt");
        File.WriteAllText(file, "x");
        var r = BackupTargetCheck.Check(Path.Combine(file, "unter"), Data, getEnv: NoEnv);
        Assert.False(r.IsValid);
        Assert.Contains("Datei", r.Error);
    }

    [Fact]
    public void A_folder_that_may_not_be_written_fails_the_probe_with_a_german_sentence()
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Path.Combine(Out, "nur-lesen");
        Directory.CreateDirectory(folder);
        var user = Environment.UserDomainName + "\\" + Environment.UserName;
        if (Icacls(folder, "/deny", $"{user}:(WD,AD)") != 0) return;   // no icacls: nothing to test here
        try
        {
            var r = BackupTargetCheck.Check(folder, Data, getEnv: NoEnv);
            Assert.False(r.IsValid);
            Assert.Contains("nicht schreiben", r.Error);
            Assert.DoesNotContain("Exception", r.Error);
            Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
        }
        finally { Icacls(folder, "/remove:d", user); }
    }

    private static int Icacls(string folder, string verb, string arg)
    {
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("icacls", $"\"{folder}\" {verb} \"{arg}\"")
                { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
            p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception) { return -1; }
    }

    // ---- warnings ----

    [Fact]
    public void Same_drive_as_the_data_folder_is_a_warning_not_an_error()
    {
        var r = BackupTargetCheck.Check(Out, Data, getEnv: NoEnv);
        Assert.True(r.IsValid);
        var w = Assert.Single(r.Warnings, x => x.Kind == BackupTargetWarningKind.SameDrive);
        Assert.Equal("Liegt auf derselben Festplatte wie deine Daten – bei einem Defekt wären beide weg. Besser: USB-Stick, NAS oder Netzlaufwerk.", w.Message);
    }

    [Fact]
    public void SameVolume_compares_drive_roots_and_ignores_case()
    {
        Assert.True(BackupTargetCheck.SameVolume(@"C:\a", @"c:\b\c"));
        Assert.True(BackupTargetCheck.SameVolume(@"\\nas\regard\x", @"\\NAS\Regard\y"));
        Assert.False(BackupTargetCheck.SameVolume(@"C:\a", @"\\nas\regard\y"));
    }

    [Theory]
    [InlineData(@"C:\Users\x\OneDrive\Regard-Sicherungen", "OneDrive")]
    [InlineData(@"C:\Users\x\OneDrive - Firma GmbH\Dokumente", "OneDrive")]
    [InlineData(@"D:\Dropbox\Regard", "Dropbox")]
    [InlineData(@"C:\Users\x\iCloudDrive\Regard", "iCloud")]
    [InlineData(@"C:\Users\x\Google Drive\Regard", "Google Drive")]
    [InlineData(@"G:\Google Drive\Meine Ablage", "Google Drive")]
    public void Known_cloud_sync_folders_are_recognised_by_the_path(string path, string service)
    {
        Assert.Equal(service, BackupTargetCheck.CloudService(path, NoEnv));
    }

    [Theory]
    [InlineData(@"D:\Sicherungen")]
    [InlineData(@"C:\Users\x\Documents\Regard-Sicherungen")]
    [InlineData(@"\\nas\regard")]
    [InlineData(@"D:\Backup-OneDriveKopie")]   // the word only inside a longer name
    public void Normal_folders_are_no_cloud_folders(string path)
    {
        Assert.Null(BackupTargetCheck.CloudService(path, NoEnv));
    }

    [Fact]
    public void The_OneDrive_environment_variables_mark_a_folder_even_when_its_name_does_not()
    {
        var env = new Dictionary<string, string> { ["OneDriveCommercial"] = @"C:\Users\x\Firma", ["OneDrive"] = @"C:\Users\x\Privat" };
        string? Get(string n) => env.GetValueOrDefault(n);
        Assert.Equal("OneDrive", BackupTargetCheck.CloudService(@"C:\Users\x\Firma\Dokumente\Sicherung", Get));
        Assert.Equal("OneDrive", BackupTargetCheck.CloudService(@"C:\Users\x\Privat\Regard", Get));
        Assert.Null(BackupTargetCheck.CloudService(@"C:\Users\x\PrivatDokumente\Regard", Get));   // prefix of a different folder name
    }

    [Fact]
    public void A_cloud_target_gets_the_cloud_warning_in_the_users_words()
    {
        var env = new Dictionary<string, string> { ["OneDrive"] = _root };
        var r = BackupTargetCheck.Check(Out, Data, getEnv: n => env.GetValueOrDefault(n));
        Assert.True(r.IsValid, r.Error);
        var w = Assert.Single(r.Warnings, x => x.Kind == BackupTargetWarningKind.CloudSync);
        Assert.Equal("OneDrive", w.Service);
        Assert.Equal("Dieser Ordner wird mit OneDrive synchronisiert. Deine Sicherungen sind unverschlüsselt und landen dann in der Cloud.", w.Message);
    }

    [Fact]
    public void Warnings_are_also_returned_when_the_target_is_refused()
    {
        var r = BackupTargetCheck.Check(Path.Combine(Data, "x"), Data, getEnv: NoEnv);
        Assert.False(r.IsValid);
        Assert.Contains(r.Warnings, w => w.Kind == BackupTargetWarningKind.SameDrive);
    }
}
