using System.Text.Json;
using Microsoft.Data.Sqlite;
using Regard.Cli;

namespace Regard.Cli.Tests;

/// <summary>A clock that stands still (local offset +02:00).</summary>
public sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.CreateCustomTimeZone("test", Now.Offset, "test", "test");
}

public sealed record CliResult(int Code, string Out, string Err)
{
    public JsonElement Json() => JsonDocument.Parse(Out).RootElement.Clone();
}

/// <summary>Runs commands in-process against a fresh temp data folder; never touches real data and never starts a program.</summary>
public sealed class CliSandbox : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "regard-cli-tests-" + Guid.NewGuid().ToString("N"));

    /// <summary>The fixed "today" of the CLI tests: Monday 2026-06-15.</summary>
    public static readonly DateTime Today = new(2026, 6, 15);

    /// <summary>The clock of the runs: fixed at <see cref="Today"/> 10:00 (+02:00); tests that need another moment set their own.</summary>
    public TimeProvider Time { get; set; } = new FixedTime(new DateTimeOffset(Today.AddHours(10), TimeSpan.FromHours(2)));

    /// <summary>
    /// Like a real data folder, the sandbox exists with its database before the first command (the CLI refuses a --data-dir
    /// without regard.db unless --create is given; that rule has its own tests).
    /// </summary>
    public CliSandbox() => Regard.Core.Data.RegardDatabase.Open(Dir);

    /// <summary>The output language of the runs (REGARD_LANG). The older tests check the German texts, so German is the default; <c>LocalizationCliTests</c> runs both.</summary>
    public string Language { get; set; } = "de";
    public List<string> OpenedFiles { get; } = new();
    public List<string> RevealedFiles { get; } = new();
    /// <summary>The mailto: links the runs opened (no mail program is ever started).</summary>
    public List<string> OpenedUris { get; } = new();

    /// <summary>A folder next to the data folder for backups and exports (a backup inside the data folder is refused).</summary>
    public string OutDir => Dir + "-out";

    public string OutFile(string name)
    {
        Directory.CreateDirectory(OutDir);
        return Path.Combine(OutDir, name);
    }

    public CliResult Run(params string[] args)
    {
        var all = new List<string> { "--data-dir", Dir };
        all.AddRange(args);
        var o = new StringWriter();
        var e = new StringWriter();
        var env = new CliEnvironment { GetEnv = name => name == "REGARD_LANG" ? Language : null, OpenFile = OpenedFiles.Add, RevealFile = RevealedFiles.Add, OpenUri = OpenedUris.Add, Time = Time };
        var code = CliEntry.Run(all, o, e, env);
        return new CliResult(code, o.ToString(), e.ToString());
    }

    /// <summary>Runs with --json, asserts exit code 0 and returns the parsed output.</summary>
    public JsonElement Json(params string[] args)
    {
        var r = Run([.. args, "--json"]);
        Assert.True(r.Code == 0, $"exit {r.Code}: {r.Err}{r.Out}");
        return r.Json();
    }

    public CliResult Ok(params string[] args)
    {
        var r = Run(args);
        Assert.True(r.Code == 0, $"exit {r.Code}: {r.Err}{r.Out}");
        return r;
    }

    public long AddContact(params string[] options) => Json(["contact", "add", .. options]).GetProperty("id").GetInt64();

    public string NewFile(string name, string content = "hello")
    {
        Directory.CreateDirectory(Dir);
        var path = Path.Combine(Dir, "src-" + name);
        File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var dir in new[] { Dir, OutDir })
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
