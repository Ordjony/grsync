using GitRepoSync.Core.Repos;

namespace GitRepoSync.Core.Sync;

public enum SyncState
{
    Running,
    Updated,
    Fetched,
    UpToDate,
    Skipped,
    Failed,
}

/// <summary>
/// Where one repo's sync stands, with a one-line explanation.
/// </summary>
public sealed record SyncResult(RepoEntry Repo, SyncState State, string Message)
{
    public bool IsFinished => State != SyncState.Running;
}

/// <summary>
/// How many repos to sync at once, how long one git command may run, and whether to switch repos to their configured branch.
/// </summary>
public sealed record SyncOptions(int MaxParallelism, TimeSpan GitTimeout, bool SwitchToConfiguredBranch = false)
{
    public static SyncOptions Default { get; } = new(Math.Clamp(Environment.ProcessorCount, 2, 8), TimeSpan.FromMinutes(2));
}
