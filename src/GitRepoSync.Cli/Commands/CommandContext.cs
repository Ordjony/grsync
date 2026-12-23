using System.CommandLine;
using GitRepoSync.Core.Repos;

namespace GitRepoSync.Cli.Commands;

/// <summary>
/// What every command action needs: the repo list store and where to write.
/// </summary>
internal sealed class CommandContext(ParseResult parseResult)
{
    public RepoListStore Store { get; } = new(ConfigLocation.Resolve(parseResult.GetValue(GrsCommand.ConfigOption)));

    public TextWriter Out { get; } = parseResult.InvocationConfiguration.Output;

    public TextWriter Error { get; } = parseResult.InvocationConfiguration.Error;

    public bool UseColor =>
        ReferenceEquals(Out, Console.Out)
        && !Console.IsOutputRedirected
        && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));

    public static Func<ParseResult, CancellationToken, Task<int>> Handle(
        Func<CommandContext, ParseResult, CancellationToken, Task<int>> action) =>
        async (parseResult, cancellationToken) =>
        {
            var context = new CommandContext(parseResult);
            try
            {
                return await action(context, parseResult, cancellationToken);
            }
            catch (RepoListException exception)
            {
                await context.Error.WriteLineAsync($"grsync: {exception.Message}");
                return ExitCodes.InvalidInput;
            }
        };
}
