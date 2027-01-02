using GitRepoSync.Core.Git;

namespace GitRepoSync.Core.Repos;

public static class RepositoryScanner
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(30);

    public static async Task<List<string>> FindAsync(
        string root, bool recursive, IEnumerable<string> excludedNames, CancellationToken cancellationToken)
    {
        var skipped = excludedNames.ToHashSet(RepoPath.Comparer);
        skipped.Add(".git");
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
                    if (skipped.Contains(Path.GetFileName(folder)))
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
