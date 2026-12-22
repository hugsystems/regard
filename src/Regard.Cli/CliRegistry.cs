using Regard.Cli.Commands;

namespace Regard.Cli;

/// <summary>Every command of the CLI, in the order of the help text.</summary>
public static class CliRegistry
{
    public static IReadOnlyList<CliCommand> All { get; } = new[]
    {
        ContactCommands.All(), MailCommands.All(), ContactPartCommands.All(), TagCommands.All(), ActivityCommands.All(), TaskCommands.All(),
        HistoryCommands.All(), NoteCommands.All(), AttachCommands.All(), SearchCommands.All(), ExportCommands.All(),
        BackupCommands.All(), StatusCommands.All(), LabelCommands.All(), StatsCommands.All(), DemoCommands.All(), DataCareCommands.All(),
        SettingsCommands.All(), UpdateCommands.All(),
    }.SelectMany(x => x).ToList();
}
