using System.CommandLine;
using GitRepoSync.Cli.Commands;
using GitRepoSync.Core.Repos;

namespace GitRepoSync.Cli;

/// <summary>
/// The <c>grsync</c> command tree.
/// </summary>
public static class GrsCommand
{
    public static Option<string?> ConfigOption { get; } = new("--config")
    {
        Description = $"Repo list file to use. Defaults to ${ConfigLocation.EnvironmentVariable}, then the per-user config folder.",
        HelpName = "file",
        Recursive = true,
    };

    public static async Task<int> InvokeAsync(string[] args, InvocationConfiguration? configuration = null)
    {
        var parseResult = Create().Parse(args);
        var exitCode = await parseResult.InvokeAsync(configuration);

        return parseResult.Errors.Count > 0 ? ExitCodes.InvalidInput : exitCode;
    }

    public static RootCommand Create()
    {
        var root = new RootCommand("Keep local git repositories up to date. Run without a command to open the terminal UI.")
        {
            ConfigOption,
            RepoCommands.Add(),
            ScanCommand.Create(),
            RepoCommands.Remove(),
            RepoCommands.List(),
            RepoCommands.Branch(),
            RepoCommands.Enable(),
            RepoCommands.Disable(),
            GroupCommands.Create(),
            SyncCommand.Create(),
            TuiCommand.Create(),
        };

        root.SetAction((parseResult, cancellationToken) => IsInteractiveTerminal()
            ? TuiCommand.RunAsync(parseResult, cancellationToken)
            : Task.FromResult(root.Parse(["--help"]).Invoke(parseResult.InvocationConfiguration)));

        return root;
    }

    private static bool IsInteractiveTerminal() => !Console.IsInputRedirected && !Console.IsOutputRedirected;
}
