using System.CommandLine;
using GitRepoSync.Core.Repos;

namespace GitRepoSync.Cli.Commands;

internal static class RepoCommands
{
    public static Command Add()
    {
        var path = new Argument<string>("path") { Description = "Folder of the git repository." };
        var name = new Option<string?>("--name", "-n") { Description = "Name to refer to the repo by. Defaults to the folder name." };
        var groups = GroupOption("Group to put the repo in. Repeat for several groups.");
        var branch = new Option<string?>("--branch", "-b") { Description = "Only pull while this branch is checked out; on any other branch just fetch." };

        var command = new Command("add", "Add a repository to the list.") { path, name, groups, branch };
        command.SetAction(CommandContext.Handle(async (context, parseResult, cancellationToken) =>
        {
            var fullPath = RepoPath.Normalize(parseResult.GetRequiredValue(path));
            if (!Directory.Exists(fullPath))
            {
                throw new RepoListException($"Folder '{fullPath}' does not exist.");
            }

            var list = await context.Store.UpdateAsync(
                current => current.Add(fullPath, parseResult.GetValue(name), parseResult.GetValue(groups), parseResult.GetValue(branch)),
                cancellationToken);

            var added = list.Find(fullPath);
            await context.Out.WriteLineAsync($"Added '{added.Name}' ({added.Path}){FormatGroups(added)}{FormatBranch(added)}.");
            return ExitCodes.Success;
        }));

        return command;
    }

    public static Command Remove()
    {
        var repo = RepoArgument();

        var command = new Command("remove", "Remove a repository from the list. The folder itself is left alone.") { repo };
        command.Aliases.Add("rm");
        command.SetAction(CommandContext.Handle(async (context, parseResult, cancellationToken) =>
        {
            var reference = parseResult.GetRequiredValue(repo);
            RepoEntry? removed = null;
            await context.Store.UpdateAsync(
                current =>
                {
                    removed = current.Find(reference);
                    return current.Remove(reference);
                },
                cancellationToken);

            await context.Out.WriteLineAsync($"Removed '{removed!.Name}'.");
            return ExitCodes.Success;
        }));

        return command;
    }

    public static Command List()
    {
        var group = new Option<string?>("--group", "-g") { Description = "Only list repos in this group." };

        var command = new Command("list", "List the repositories.") { group };
        command.Aliases.Add("ls");
        command.SetAction(CommandContext.Handle(async (context, parseResult, cancellationToken) =>
        {
            var list = await context.Store.LoadAsync(cancellationToken);
            var groupFilter = parseResult.GetValue(group);
            if (groupFilter is not null && !list.Groups.Contains(groupFilter, StringComparer.OrdinalIgnoreCase))
            {
                throw new RepoListException($"There is no group '{groupFilter}'.");
            }

            var repos = list.Repos.Where(entry => groupFilter is null || entry.IsInGroup(groupFilter)).ToList();
            if (repos.Count == 0)
            {
                await context.Out.WriteLineAsync($"No repos yet. Add one with: grsync add <path>   (list file: {context.Store.FilePath})");
                return ExitCodes.Success;
            }

            await WriteTableAsync(context.Out, repos);
            return ExitCodes.Success;
        }));

        return command;
    }

    public static Command Branch()
    {
        var repo = RepoArgument();
        var branch = new Argument<string?>("branch") { Description = "Branch to pull into; sync only fetches while another one is checked out.", Arity = ArgumentArity.ZeroOrOne };
        var clear = new Option<bool>("--clear") { Description = "Pull into whatever branch is checked out again." };

        var command = new Command("branch", "Set or clear the only branch sync pulls into.") { repo, branch, clear };
        command.SetAction(CommandContext.Handle(async (context, parseResult, cancellationToken) =>
        {
            var reference = parseResult.GetRequiredValue(repo);
            var newBranch = parseResult.GetValue(branch);
            var hasBranch = newBranch is not null;
            if (hasBranch == parseResult.GetValue(clear))
            {
                throw new RepoListException("Give either a branch name or --clear.");
            }

            var list = await context.Store.UpdateAsync(current => current.SetBranch(reference, newBranch), cancellationToken);

            var updated = list.Find(reference);
            await context.Out.WriteLineAsync(updated.Branch is null
                ? $"'{updated.Name}' pulls into any checked-out branch."
                : $"'{updated.Name}' pulls only into '{updated.Branch}' and just fetches on other branches.");
            return ExitCodes.Success;
        }));

        return command;
    }

    public static Command Enable() => EnabledCommand("enable", "Include a repository in syncs again.", enabled: true);

    public static Command Disable() => EnabledCommand("disable", "Keep a repository in the list but leave it out of syncs.", enabled: false);

    internal static Argument<string> RepoArgument() => new("repo") { Description = "Name or path of a repo in the list." };

    internal static Option<string[]> GroupOption(string description) => new("--group", "-g")
    {
        Description = description,
        DefaultValueFactory = _ => [],
    };

    private static Command EnabledCommand(string name, string description, bool enabled)
    {
        var repo = RepoArgument();

        var command = new Command(name, description) { repo };
        command.SetAction(CommandContext.Handle(async (context, parseResult, cancellationToken) =>
        {
            var reference = parseResult.GetRequiredValue(repo);
            var list = await context.Store.UpdateAsync(current => current.SetEnabled(reference, enabled), cancellationToken);

            await context.Out.WriteLineAsync($"'{list.Find(reference).Name}' is {(enabled ? "enabled" : "disabled")}.");
            return ExitCodes.Success;
        }));

        return command;
    }

    private static string FormatGroups(RepoEntry repo) =>
        repo.Groups.Count == 0 ? string.Empty : $" in {string.Join(", ", repo.Groups)}";

    private static string FormatBranch(RepoEntry repo) =>
        repo.Branch is null ? string.Empty : $", pulling only into '{repo.Branch}'";

    private static async Task WriteTableAsync(TextWriter output, IReadOnlyList<RepoEntry> repos)
    {
        string[] header = ["NAME", "GROUPS", "BRANCH", "SYNC", "PATH"];
        var rows = repos
            .Select(repo => new[] { repo.Name, string.Join(",", repo.Groups), repo.Branch ?? "*", repo.Enabled ? "on" : "off", repo.Path })
            .Prepend(header)
            .ToList();

        var widths = Enumerable.Range(0, header.Length - 1)
            .Select(column => rows.Max(row => row[column].Length))
            .ToList();

        foreach (var row in rows)
        {
            var padded = row.Take(widths.Count).Select((cell, column) => cell.PadRight(widths[column]));
            await output.WriteLineAsync(string.Join("  ", [.. padded, row[^1]]));
        }
    }
}
