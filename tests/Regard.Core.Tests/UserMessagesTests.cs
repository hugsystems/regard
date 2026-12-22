using Microsoft.Data.Sqlite;

namespace Regard.Core.Tests;

public class UserMessagesTests
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // these tests check the German texts

    [Fact]
    public void Missing_folder_names_the_path_and_asks_about_the_drive()
    {
        var m = UserMessages.Describe(new DirectoryNotFoundException(@"Could not find a part of the path 'Q:\nope'."));
        Assert.Contains(@"Q:\nope", m);
        Assert.Contains("nicht gefunden", m);
        Assert.Contains("Laufwerk", m);
        Assert.DoesNotContain("Could not", m);
        Assert.DoesNotContain("Exception", m);
    }

    [Fact]
    public void Access_denied_is_a_german_sentence_with_the_given_path()
    {
        var m = UserMessages.Describe(new UnauthorizedAccessException("Access to the path 'C:\\Windows\\x' is denied."), @"C:\Windows\x");
        Assert.Contains("darf nicht geschrieben", m);
        Assert.Contains(@"C:\Windows\x", m);
        Assert.DoesNotContain("denied", m);
    }

    [Fact]
    public void Path_too_long_is_explained()
    {
        var m = UserMessages.Describe(new PathTooLongException());
        Assert.Contains("zu lang", m);
    }

    [Theory]
    [InlineData(unchecked((int)0x80070070), "voll")]      // ERROR_DISK_FULL
    [InlineData(unchecked((int)0x80070027), "voll")]      // ERROR_HANDLE_DISK_FULL
    [InlineData(unchecked((int)0x80070020), "anderen Programm")]   // sharing violation
    [InlineData(unchecked((int)0x80070035), "Netzwerk")]  // network path not found
    [InlineData(unchecked((int)0x80070043), "Netzwerk")]  // network name not found
    [InlineData(unchecked((int)0x80070015), "nicht bereit")]
    [InlineData(unchecked((int)0x80070013), "schreibgeschützt")]
    [InlineData(unchecked((int)0x800700B7), "schon eine Datei oder einen Ordner")]   // ERROR_ALREADY_EXISTS (a file where the folder should be)
    public void IO_errors_are_mapped_by_their_win32_code(int hresult, string expected)
    {
        var ex = new IOException("irgendein englischer Text", hresult);
        var m = UserMessages.Describe(ex, @"D:\Sicherung");
        Assert.Contains(expected, m);
        Assert.DoesNotContain("englischer", m);
        Assert.DoesNotContain("IOException", m);
    }

    [Fact]
    public void An_unknown_io_error_shows_the_error_code_not_the_english_text()
    {
        var m = UserMessages.Describe(new IOException("Something odd happened with the thing", unchecked((int)0x80070BB8)), @"D:\x");
        Assert.DoesNotContain("odd", m);
        Assert.Contains("0x80070BB8", m);
        Assert.Contains(@"D:\x", m);
    }

    [Fact]
    public void The_real_framework_error_for_a_file_in_place_of_a_folder_is_german()
    {
        var file = Path.Combine(Path.GetTempPath(), "regard-um-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(file, "x");
        try
        {
            var ex = Assert.ThrowsAny<IOException>(() => Directory.CreateDirectory(file));
            var m = UserMessages.Describe(ex);
            Assert.Contains("schon eine Datei oder einen Ordner", m);
            Assert.DoesNotContain("Cannot create", m);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Our_own_german_messages_pass_through_and_the_type_name_never_shows()
    {
        Assert.Equal("Bitte Nachname oder Firma angeben.", UserMessages.Describe(new RegardValidationException("k", "Bitte Nachname oder Firma angeben.")));
        Assert.Equal("Eine deutsche Meldung.", UserMessages.Describe(new InvalidDataException("Eine deutsche Meldung.")));
        var other = UserMessages.Describe(new NotImplementedException("kaputt"));
        Assert.StartsWith("Unerwarteter Fehler:", other);
        Assert.DoesNotContain("NotImplementedException", other);
    }

    [Fact]
    public void A_locked_database_and_a_foreign_file_get_their_own_sentences()
    {
        var locked = new SqliteException("database is locked", 5);
        Assert.Contains("gesperrt", UserMessages.Describe(locked));
        var notDb = new SqliteException("file is not a database", 26);
        Assert.Contains("keine Regard-Datenbank", UserMessages.Describe(notDb));
    }

    [Fact]
    public void A_single_inner_exception_of_an_aggregate_is_described()
    {
        var agg = new AggregateException(new DirectoryNotFoundException("Could not find a part of the path 'X:\\a'."));
        Assert.Contains("X:\\a", UserMessages.Describe(agg));
    }
}
