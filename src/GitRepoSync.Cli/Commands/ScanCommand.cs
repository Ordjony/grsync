using System.CommandLine;
using GitRepoSync.Core.Repos;

namespace GitRepoSync.Cli.Commands;

internal static class ScanCommand
{
    public static Command Create()
    {
        var path = new Argument<string>("path") { Description = "Folder containing repositories to add." };
        var recursive = new Option<bool>("--recursive", "-r") { Description = "Scan all levels of subfolders." };
        var exclude = new Option<string[]>("--exclude-dir")
        {
            HelpName = "name",
            Description = "Skip directories by exact name. Repeat to exclude multiple names.",
            // Let the parser recognize following options (especially --help) before validating names.
            Arity = ArgumentArity.ZeroOrMore
        };
        exclude.Validators.Add(result =>
        {
            if (result.Tokens.Count != result.IdentifierTokenCount || result.Tokens.Any(token => token.Value.Length == 0))
            {
                result.AddError("Each --exclude-dir requires a directory name.");
            }
        });
        var group = new Option<string?>("--group", "-g") { Description = "Group to put newly added repos in.", HelpName = "group" };
        var branch = new Option<string?>("--branch", "-b") { Description = "Only pull newly added repos while this branch is checked out.", HelpName = "branch" };
        var command = new Command("scan", "Find git repositories in subfolders and add them to the list.") { path, recursive, exclude, group, branch };
        command.SetAction(CommandContext.Handle(async (context, parseResult, cancellationToken) =>
        {
            var input = parseResult.GetRequiredValue(path);
            string folder;
            try
            {
                folder = RepoPath.Normalize(input);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                throw new RepoListException($"Invalid folder path '{input}'.", exception);
            }

            if (!Directory.Exists(folder))
            {
                throw new RepoListException($"Folder '{folder}' does not exist.");
            }

            var paths = await RepositoryScanner.FindAsync(
                folder, parseResult.GetValue(recursive), parseResult.GetValue(exclude) ?? [], cancellationToken);
            if (paths.Count == 0)
            {
                await context.Out.WriteLineAsync($"No git repositories found in subfolders of '{folder}'.");
                return ExitCodes.Success;
            }

            var groupName = parseResult.GetValue(group);
            string[] groups = groupName is null ? [] : [groupName];
            var branchName = parseResult.GetValue(branch);
            var added = new List<RepoEntry>();
            await context.Store.UpdateAsync(list =>
            {
                var knownPaths = list.Repos.Select(repo => repo.Path).ToHashSet(RepoPath.Comparer);
                var names = list.Repos.Select(repo => repo.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var repoPath in paths.Order(RepoPath.Comparer))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!knownPaths.Add(repoPath))
                    {
                        continue;
                    }

                    var folderName = Path.GetFileName(repoPath).Trim();
                    var baseName = folderName.Length == 0 ? "repo" : folderName;
                    var name = baseName;
                    for (var suffix = 2; !names.Add(name); suffix++)
                    {
                        name = $"{baseName}-{suffix}";
                    }

                    // Keep folder names ending in whitespace intact through RepoPath.Normalize.
                    list = list.Add(repoPath + Path.DirectorySeparatorChar, name, groups, branchName);
                    added.Add(list.Repos[^1]);
                }

                return list;
            }, cancellationToken);

            foreach (var repo in added)
            {
                await context.Out.WriteLineAsync($"Added '{repo.Name}' ({repo.Path}).");
            }

            if (added.Count == 0)
            {
                await context.Out.WriteLineAsync("All repositories found are already in the list.");
            }

            return ExitCodes.Success;
        }));

        return command;
    }
}
