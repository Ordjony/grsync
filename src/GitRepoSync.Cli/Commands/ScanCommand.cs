using System.CommandLine;
using GitRepoSync.Core.Git;
using GitRepoSync.Core.Repos;

namespace GitRepoSync.Cli.Commands;

internal static class ScanCommand
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(30);

    public static Command Create()
    {
        var path = new Argument<string>("path") { Description = "Folder containing repositories to add." };
        var recursive = new Option<bool>("--recursive", "-r") { Description = "Scan all levels of subfolders." };
        var group = new Option<string?>("--group", "-g") { Description = "Group to put newly added repos in.", HelpName = "group" };
        var branch = new Option<string?>("--branch", "-b") { Description = "Only pull newly added repos while this branch is checked out.", HelpName = "branch" };
        var command = new Command("scan", "Find git repositories in subfolders and add them to the list.") { path, recursive, group, branch };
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

            var paths = await FindRepositoriesAsync(folder, parseResult.GetValue(recursive), cancellationToken);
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

    private static async Task<List<string>> FindRepositoriesAsync(string root, bool recursive, CancellationToken cancellationToken)
    {
        var git = new GitRunner();
        var paths = new List<string>();
        var pending = new Stack<string>();
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        pending.Push(root);

        while (pending.TryPop(out var parent))
        {
            try
            {
                foreach (var folder in Directory.EnumerateDirectories(parent, "*", options))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (RepoPath.Comparer.Equals(Path.GetFileName(folder), ".git"))
                    {
                        continue;
                    }

                    var metadata = Path.Join(folder, ".git");
                    var isBare = false;
                    if (Directory.Exists(metadata) || File.Exists(metadata))
                    {
                        var result = await git.RunAsync(folder, ["rev-parse", "--is-inside-work-tree", "--show-prefix"], GitTimeout, cancellationToken);
                        if (result.Succeeded && result.Output == "true")
                        {
                            paths.Add(folder);
                        }
                    }
                    else if (File.Exists(Path.Join(folder, "HEAD")) && Directory.Exists(Path.Join(folder, "objects")))
                    {
                        var result = await git.RunAsync(folder, ["rev-parse", "--is-bare-repository"], GitTimeout, cancellationToken);
                        isBare = result.Succeeded && result.Output == "true";
                        if (isBare)
                        {
                            paths.Add(folder);
                        }
                    }

                    if (recursive && !isBare)
                    {
                        pending.Push(folder);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or GitNotFoundException or TimeoutException)
            {
                throw new RepoListException($"Could not scan '{parent}'. {exception.Message}", exception);
            }
        }

        return paths;
    }
}
