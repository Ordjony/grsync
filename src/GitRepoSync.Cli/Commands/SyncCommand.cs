using System.CommandLine;
using GitRepoSync.Core.Git;
using GitRepoSync.Core.Sync;

namespace GitRepoSync.Cli.Commands;

internal static class SyncCommand
{
    public static Command Create()
    {
        var group = new Argument<string?>("group")
        {
            Description = "Group to sync. Syncs every enabled repo when left out.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var parallel = new Option<int>("--parallel", "-p")
        {
            Description = "How many repos to sync at once.",
            DefaultValueFactory = _ => SyncOptions.Default.MaxParallelism,
        };
        var timeout = new Option<int>("--timeout")
        {
            Description = "Seconds one git command may run before the repo is reported as failed.",
            DefaultValueFactory = _ => (int)SyncOptions.Default.GitTimeout.TotalSeconds,
        };
        parallel.Validators.Add(result => RequirePositive(result, parallel));
        timeout.Validators.Add(result => RequirePositive(result, timeout));

        var command = new Command("sync", "Fast-forward repositories to their upstream branches.") { group, parallel, timeout };
        command.Aliases.Add("pull");
        command.SetAction(CommandContext.Handle(async (context, parseResult, cancellationToken) =>
        {
            var list = await context.Store.LoadAsync(cancellationToken);
            var repos = list.SelectForSync(parseResult.GetValue(group));
            if (repos.Count == 0)
            {
                await context.Out.WriteLineAsync("Nothing to sync.");
                return ExitCodes.Success;
            }

            var options = new SyncOptions(
                parseResult.GetValue(parallel),
                TimeSpan.FromSeconds(parseResult.GetValue(timeout)));
            var printer = new SyncResultPrinter(context.Out, context.UseColor, repos.Max(repo => repo.Name.Length));

            var results = await new RepoSyncer(new GitRunner()).SyncAsync(repos, options, printer.Print, cancellationToken);

            await context.Out.WriteLineAsync();
            await context.Out.WriteLineAsync(SyncResultPrinter.Summary(results));
            return results.Any(result => result.State == SyncState.Failed) ? ExitCodes.SyncFailed : ExitCodes.Success;
        }));

        return command;
    }

    private static void RequirePositive(System.CommandLine.Parsing.OptionResult result, Option<int> option)
    {
        if (result.GetValueOrDefault<int>() < 1)
        {
            result.AddError($"{option.Name} must be at least 1.");
        }
    }
}
