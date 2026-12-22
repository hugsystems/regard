namespace Regard.Core.Tests;

public class DataFolderGuardTests : IDisposable
{
    private readonly IDisposable _german = Regard.Localization.Loc.Scope("de");   // these tests check the German texts

    private readonly string _root = Path.Combine(Path.GetTempPath(), "regard-guard-" + Guid.NewGuid().ToString("N"));

    public DataFolderGuardTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string Sub(string name) => Path.Combine(_root, name);

    private static Func<string, string?> Env(string? value) => name => name == DataLocation.EnvVariable ? value : null;

    [Fact]
    public void Inspect_tells_missing_empty_regard_and_foreign_apart()
    {
        Assert.Equal(DataFolderState.Missing, DataFolderGuard.Inspect(Sub("gibt-es-nicht")));

        Directory.CreateDirectory(Sub("leer"));
        Assert.Equal(DataFolderState.Empty, DataFolderGuard.Inspect(Sub("leer")));

        Directory.CreateDirectory(Path.Combine(Sub("nur-logs"), "logs"));
        Assert.Equal(DataFolderState.Empty, DataFolderGuard.Inspect(Sub("nur-logs")));

        RegardDatabase.Open(Sub("daten"));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Assert.Equal(DataFolderState.Regard, DataFolderGuard.Inspect(Sub("daten")));
        Assert.True(DataFolderGuard.IsRegardData(Sub("daten")));

        Directory.CreateDirectory(Sub("fremd"));
        File.WriteAllText(Path.Combine(Sub("fremd"), "important.txt"), "x");
        Assert.Equal(DataFolderState.Foreign, DataFolderGuard.Inspect(Sub("fremd")));

        Directory.CreateDirectory(Sub("fremde-db"));
        File.WriteAllText(Path.Combine(Sub("fremde-db"), "regard.db"), "kein sqlite");
        Assert.Equal(DataFolderState.Foreign, DataFolderGuard.Inspect(Sub("fremde-db")));

        File.WriteAllText(Sub("eine-datei"), "x");
        Assert.Equal(DataFolderState.Foreign, DataFolderGuard.Inspect(Sub("eine-datei")));
    }

    [Fact]
    public void A_sqlite_file_without_the_regard_tables_is_foreign()
    {
        var dir = Sub("anderes-sqlite");
        Directory.CreateDirectory(dir);
        var cs = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(dir, "regard.db"), Pooling = false }.ToString();
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection(cs))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TABLE kunden(id INTEGER PRIMARY KEY, name TEXT)";
            cmd.ExecuteNonQuery();
        }
        Assert.Equal(DataFolderState.Foreign, DataFolderGuard.Inspect(dir));
        var check = DataFolderGuard.Check(false, dir);
        Assert.False(check.IsOk);
        Assert.False(check.CanCreate);   // not even "Neu anlegen": there is a regard.db that is not ours
    }

    [Fact]
    public void An_environment_variable_that_points_to_a_missing_folder_is_a_problem_unless_create_is_given()
    {
        var typo = Sub("envtypo");
        var check = DataFolderGuard.Check(false, null, create: false, Env(typo));
        Assert.False(check.IsOk);
        Assert.Equal(DataFolderSource.Environment, check.Source);
        Assert.Equal(DataFolderState.Missing, check.State);
        Assert.True(check.CanCreate);
        Assert.Contains(DataLocation.EnvVariable, check.Problem);
        Assert.Contains("gibt es nicht", check.Problem);
        Assert.False(Directory.Exists(typo));   // checking creates nothing

        Assert.True(DataFolderGuard.Check(false, null, create: true, Env(typo)).IsOk);
    }

    [Fact]
    public void An_environment_folder_without_regard_data_is_a_problem_but_a_regard_folder_is_fine()
    {
        Directory.CreateDirectory(Sub("leer"));
        var empty = DataFolderGuard.Check(false, null, false, Env(Sub("leer")));
        Assert.False(empty.IsOk);
        Assert.Contains("keine Regard-Daten", empty.Problem);

        Directory.CreateDirectory(Sub("fremd"));
        File.WriteAllText(Path.Combine(Sub("fremd"), "x.txt"), "x");
        Assert.False(DataFolderGuard.Check(false, null, false, Env(Sub("fremd"))).IsOk);
        Assert.True(DataFolderGuard.Check(false, null, true, Env(Sub("fremd"))).IsOk);   // "Neu anlegen" next to foreign files is allowed

        RegardDatabase.Open(Sub("daten"));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Assert.True(DataFolderGuard.Check(false, null, false, Env(Sub("daten"))).IsOk);
    }

    [Fact]
    public void An_explicit_data_dir_wins_over_the_environment_and_is_checked_the_same_way()
    {
        var check = DataFolderGuard.Check(false, Sub("explizit"), false, Env(Sub("env")));
        Assert.Equal(DataFolderSource.Explicit, check.Source);
        Assert.Equal(Sub("explizit"), check.Location.DataDir);
        Assert.False(check.IsOk);
    }

    [Fact]
    public void The_default_folder_and_the_demo_are_not_checked_they_are_created_on_first_start()
    {
        var def = DataFolderGuard.Check(false, null, false, Env(null), localAppData: Sub("local"));
        Assert.True(def.IsOk);
        Assert.Equal(DataFolderSource.Default, def.Source);
        Assert.Equal(Path.Combine(Sub("local"), "Regard"), def.Location.DataDir);

        var demo = DataFolderGuard.Check(true, null, false, Env(null), localAppData: Sub("local"));
        Assert.True(demo.IsOk);
        Assert.True(demo.Location.IsDemo);
    }
}
