using System.CommandLine;

namespace GitRepoSync.Cli.Commands;

internal static class GroupCommands
{
    public static Command Create() => new("group", "Manage which groups repositories belong to.")
    {
        List(),
        Add(),
        Remove(),
    };

    private static Command List()
    {
        var command = new Command("list", "List the groups and how many repos each has.");
        command.Aliases.Add("ls");
        command.SetAction(CommandContext.Handle(async (context, _, cancellationToken) =>
        {
            var list = await context.Store.LoadAsync(cancellationToken);
            if (list.Groups.Count == 0)
            {
                await context.Out.WriteLineAsync("No groups yet. Add one with: grsync group add <repo> <group>");
                return ExitCodes.Success;
            }

            var width = list.Groups.Max(group => group.Length);
            foreach (var group in list.Groups)
            {
                var count = list.Repos.Count(repo => repo.IsInGroup(group));
                await context.Out.WriteLineAsync($"{group.PadRight(width)}  {count} repo(s)");
            }

            return ExitCodes.Success;
        }));

        return command;
    }

    private static Command Add()
    {
        var repo = RepoCommands.RepoArgument();
        var groups = new Argument<string[]>("group") { Description = "Groups to add the repo to.", Arity = ArgumentArity.OneOrMore };

        var command = new Command("add", "Add a repository to one or more groups.") { repo, groups };
        command.SetAction(CommandContext.Handle(async (context, parseResult, cancellationToken) =>
        {
            var reference = parseResult.GetRequiredValue(repo);
            var list = await context.Store.UpdateAsync(
                current => current.AddToGroups(reference, parseResult.GetRequiredValue(groups)),
                cancellationToken);

            var updated = list.Find(reference);
            await context.Out.WriteLineAsync($"'{updated.Name}' is in {string.Join(", ", updated.Groups)}.");
            return ExitCodes.Success;
        }));

        return command;
    }

    private static Command Remove()
    {
        var repo = RepoCommands.RepoArgument();
        var group = new Argument<string>("group") { Description = "Group to take the repo out of." };

        var command = new Command("remove", "Take a repository out of a group.") { repo, group };
        command.Aliases.Add("rm");
        command.SetAction(CommandContext.Handle(async (context, parseResult, cancellationToken) =>
        {
            var reference = parseResult.GetRequiredValue(repo);
            var groupName = parseResult.GetRequiredValue(group);
            var list = await context.Store.UpdateAsync(current => current.RemoveFromGroup(reference, groupName), cancellationToken);

            await context.Out.WriteLineAsync($"Removed '{list.Find(reference).Name}' from {groupName}.");
            return ExitCodes.Success;
        }));

        return command;
    }
}
