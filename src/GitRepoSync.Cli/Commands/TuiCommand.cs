using System.CommandLine;
using GitRepoSync.Cli.Tui;

namespace GitRepoSync.Cli.Commands;

internal static class TuiCommand
{
    public static Command Create()
    {
        var command = new Command("tui", "Open the terminal UI.");
        command.SetAction(RunAsync);
        return command;
    }

    public static Task<int> RunAsync(ParseResult parseResult, CancellationToken cancellationToken) =>
        CommandContext.Handle((context, _, _) => Task.FromResult(TuiApp.Run(context.Store)))(parseResult, cancellationToken);
}
