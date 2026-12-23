using GitRepoSync.Core.Git;
using GitRepoSync.Core.Repos;

namespace GitRepoSync.Core.Sync;

/// <summary>
/// Fast-forwards local repositories to their upstream branches, or only fetches those not on their configured branch.
/// </summary>
public sealed class RepoSyncer(GitRunner git)
{
    /// <summary>
    /// Syncs the repos concurrently and returns their results in input order.
    /// </summary>
    /// <param name="onProgress">Called from worker threads when a repo starts and when it finishes.</param>
    public async Task<IReadOnlyList<SyncResult>> SyncAsync(
        IReadOnlyList<RepoEntry> repos,
        SyncOptions options,
        Action<SyncResult>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        var results = new SyncResult[repos.Count];
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, options.MaxParallelism),
            CancellationToken = cancellationToken,
        };

        await Parallel.ForEachAsync(Enumerable.Range(0, repos.Count), parallelOptions, async (index, token) =>
        {
            onProgress?.Invoke(new SyncResult(repos[index], SyncState.Running, "syncing"));
            results[index] = await SyncOneAsync(repos[index], options.GitTimeout, token);
            onProgress?.Invoke(results[index]);
        });

        return results;
    }

    public async Task<SyncResult> SyncOneAsync(RepoEntry repo, TimeSpan gitTimeout, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(repo.Path))
        {
            return Skipped(repo, "folder not found");
        }

        try
        {
            return await PullAsync(repo, gitTimeout, cancellationToken);
        }
        catch (TimeoutException exception)
        {
            return Failed(repo, exception.Message);
        }
        catch (GitNotFoundException exception)
        {
            return Failed(repo, exception.Message);
        }
    }

    private async Task<SyncResult> PullAsync(RepoEntry repo, TimeSpan gitTimeout, CancellationToken cancellationToken)
    {
        Task<GitResult> Git(params string[] arguments) => git.RunAsync(repo.Path, arguments, gitTimeout, cancellationToken);

        if (!(await Git("rev-parse", "--is-inside-work-tree")).Succeeded)
        {
            return Skipped(repo, "not a git repository");
        }

        var branch = await Git("symbolic-ref", "--quiet", "--short", "HEAD");
        if (repo.Branch is { } expected && !(branch.Succeeded && branch.Output == expected))
        {
            var current = branch.Succeeded ? $"on '{branch.Output}'" : "detached HEAD";
            var fetch = await Git("fetch");
            return fetch.Succeeded
                ? new SyncResult(repo, SyncState.Fetched, $"{current}, not '{expected}': fetched only")
                : Failed(repo, fetch.ErrorSummary);
        }

        if (!branch.Succeeded)
        {
            return Skipped(repo, "detached HEAD");
        }

        if (!(await Git("rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{upstream}")).Succeeded)
        {
            return Skipped(repo, $"branch '{branch.Output}' has no upstream");
        }

        var status = await Git("status", "--porcelain", "--untracked-files=no");
        if (!status.Succeeded)
        {
            return Failed(repo, status.ErrorSummary);
        }

        if (status.Output.Length > 0)
        {
            return Skipped(repo, "uncommitted changes");
        }

        var before = await Git("rev-parse", "HEAD");
        var pull = await Git("pull", "--ff-only", "--no-rebase");
        if (!pull.Succeeded)
        {
            return Failed(repo, pull.ErrorSummary);
        }

        var after = await Git("rev-parse", "HEAD");
        if (before.Output == after.Output)
        {
            return new SyncResult(repo, SyncState.UpToDate, $"{branch.Output} is up to date");
        }

        var commitCount = await Git("rev-list", "--count", $"{before.Output}..{after.Output}");
        return new SyncResult(repo, SyncState.Updated, $"{branch.Output}: pulled {commitCount.Output} commit(s), {Short(before.Output)}..{Short(after.Output)}");
    }

    private static string Short(string commit) => commit.Length > 7 ? commit[..7] : commit;

    private static SyncResult Skipped(RepoEntry repo, string reason) => new(repo, SyncState.Skipped, reason);

    private static SyncResult Failed(RepoEntry repo, string reason) => new(repo, SyncState.Failed, reason);
}
