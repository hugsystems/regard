using System.Reflection;
using Regard.Cli;

namespace Regard.Cli.Tests;

/// <summary>
/// Marks a test as the execution test of a CLI command (the command name as in <c>CliCommand.Name</c>, for example
/// <c>contact add</c>). Several attributes on one method are fine; the claim must be honest: the test runs the command
/// and checks its effect or its refusal. <see cref="CommandCoverageTests"/> collects them by reflection.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class CliCommandTestAttribute(string command) : Attribute
{
    public string Command { get; } = command;
}

public class CommandCoverageTests
{
    private static List<(string Command, string Test)> Claims() =>
        typeof(CommandCoverageTests).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .SelectMany(m => m.GetCustomAttributes<CliCommandTestAttribute>().Select(a => (a.Command, $"{m.DeclaringType!.Name}.{m.Name}")))
            .ToList();

    [Fact]
    public void Every_registered_command_has_at_least_one_execution_test()
    {
        var covered = Claims().Select(c => c.Command).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = CliRegistry.All.Select(c => c.Name).Where(n => !covered.Contains(n)).ToList();
        Assert.True(missing.Count == 0, "No [CliCommandTest] for: " + string.Join(", ", missing));
    }

    [Fact]
    public void Every_claim_names_a_command_that_exists()
    {
        var known = CliRegistry.All.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unknown = Claims().Where(c => !known.Contains(c.Command)).Select(c => $"{c.Test}: '{c.Command}'").ToList();
        Assert.True(unknown.Count == 0, "[CliCommandTest] with an unknown command: " + string.Join("; ", unknown));
    }

    [Fact]
    public void Claims_sit_on_real_tests()
    {
        // A claim on a helper method (no [Fact]/[Theory]) would count although nothing runs it.
        var notTests = typeof(CommandCoverageTests).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Where(m => m.GetCustomAttributes<CliCommandTestAttribute>().Any())
            .Where(m => !m.GetCustomAttributes<FactAttribute>().Any())
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}").ToList();
        Assert.True(notTests.Count == 0, "Not a test method: " + string.Join(", ", notTests));
    }
}
