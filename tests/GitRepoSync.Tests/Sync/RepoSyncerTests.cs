using System.Collections.Concurrent;
using GitRepoSync.Core.Git;
using GitRepoSync.Core.Repos;
using GitRepoSync.Core.Sync;
using GitRepoSync.Tests.Infrastructure;

namespace GitRepoSync.Tests.Sync;

public sealed class RepoSyncerTests : IAsyncLifetime
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(30);
    private static readonly SyncOptions Options = new(1, GitTimeout);
    private static readonly SyncOptions SwitchOptions = Options with { SwitchToConfiguredBranch = true };

    private readonly RepoSyncer _syncer = new(new GitRunner());
    private GitSandbox _sandbox = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _sandbox = await GitSandbox.CreateAsync();

    public ValueTask DisposeAsync()
    {
        _sandbox.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task SyncOneAsync_ShouldReportUpdated_WhenRemoteHasNewCommits()
    {
        var repo = await _sandbox.CloneAsync("work");
        await _sandbox.PushUpstreamCommitsAsync(2);

        var result = await _syncer.SyncOneAsync(repo, Options, Token);

        Assert.Equal(SyncState.Updated, result.State);
        Assert.Contains("pulled 2 commit(s)", result.Message);
        var remoteHead = (await _sandbox.GitAsync(_sandbox.RemotePath, "rev-parse", "main")).Output;
        Assert.Equal(remoteHead, await _sandbox.HeadAsync(repo));
    }

    [Fact]
    public async Task SyncOneAsync_ShouldReportUpToDate_WhenNothingToPull()
    {
        var repo = await _sandbox.CloneAsync("work");

        var result = await _syncer.SyncOneAsync(repo, Options, Token);

        Assert.Equal(SyncState.UpToDate, result.State);
    }

    [Fact]
    public async Task SyncOneAsync_ShouldSkip_WhenFolderIsMissing()
    {
        var repo = new RepoEntry { Name = "gone", Path = Path.Join(_sandbox.Root, "does-not-exist") };

        var result = await _syncer.SyncOneAsync(repo, Options, Token);

        Assert.Equal(new SyncResult(repo, SyncState.Skipped, "folder not found"), result);
    }

    [Fact]
    public async Task SyncOneAsync_ShouldSkip_WhenFolderIsNotGitRepository()
    {
        var path = Path.Join(Path.GetTempPath(), "grs-tests", "plain-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        try
        {
            var repo = new RepoEntry { Name = "plain", Path = path };

            var result = await _syncer.SyncOneAsync(repo, Options, Token);

            Assert.Equal(new SyncResult(repo, SyncState.Skipped, "not a git repository"), result);
        }
        finally
        {
            Directory.Delete(path);
        }
    }

    [Fact]
    public async Task SyncOneAsync_ShouldSkipWithoutPulling_WhenWorkingTreeHasUncommittedChanges()
    {
        var repo = await _sandbox.CloneAsync("work");
        await _sandbox.PushUpstreamCommitsAsync(1);
        await File.AppendAllTextAsync(Path.Join(repo.Path, "seed.txt"), "local edit", Token);
        var headBefore = await _sandbox.HeadAsync(repo);

        var result = await _syncer.SyncOneAsync(repo, Options, Token);

        Assert.Equal(new SyncResult(repo, SyncState.Skipped, "uncommitted changes"), result);
        Assert.Equal(headBefore, await _sandbox.HeadAsync(repo));
    }

    [Fact]
    public async Task SyncOneAsync_ShouldIgnoreUntrackedFiles_WhenCheckingForChanges()
    {
        var repo = await _sandbox.CloneAsync("work");
        await File.WriteAllTextAsync(Path.Join(repo.Path, "scratch.txt"), "untracked", Token);

        var result = await _syncer.SyncOneAsync(repo, Options, Token);

        Assert.Equal(SyncState.UpToDate, result.State);
    }

    [Fact]
    public async Task SyncOneAsync_ShouldSkip_WhenHeadIsDetached()
    {
        var repo = await _sandbox.CloneAsync("work");
        await _sandbox.GitAsync(repo.Path, "checkout", "--detach");

        var result = await _syncer.SyncOneAsync(repo, Options, Token);

        Assert.Equal(new SyncResult(repo, SyncState.Skipped, "detached HEAD"), result);
    }

    [Fact]
    public async Task SyncOneAsync_ShouldSkip_WhenBranchHasNoUpstream()
    {
        var repo = await _sandbox.CloneAsync("work");
        await _sandbox.GitAsync(repo.Path, "switch", "-c", "local-only");

        var result = await _syncer.SyncOneAsync(repo, Options, Token);

        Assert.Equal(new SyncResult(repo, SyncState.Skipped, "branch 'local-only' has no upstream"), result);
    }

    [Fact]
    public async Task SyncOneAsync_ShouldPull_WhenConfiguredBranchIsCheckedOut()
    {
        var repo = await _sandbox.CloneAsync("work") with { Branch = "main" };
        await _sandbox.PushUpstreamCommitsAsync(1);

        var result = await _syncer.SyncOneAsync(repo, Options, Token);

        Assert.Equal(SyncState.Updated, result.State);
    }

    [Fact]
    public async Task SyncOneAsync_ShouldFetchWithoutTouchingWorkingTree_WhenAnotherBranchIsCheckedOut()
    {
        var repo = await _sandbox.CloneAsync("work") with { Branch = "main" };
        await _sandbox.GitAsync(repo.Path, "switch", "-c", "feature");
        await File.AppendAllTextAsync(Path.Join(repo.Path, "seed.txt"), "local edit", Token);
        await _sandbox.PushUpstreamCommitsAsync(2);
        var headBefore = await _sandbox.HeadAsync(repo);

        var result = await _syncer.SyncOneAsync(repo, Options, Token);

        Assert.Equal(new SyncResult(repo, SyncState.Fetched, "on 'feature', not 'main': fetched only"), result);
        Assert.Equal(headBefore, await _sandbox.HeadAsync(repo));
        Assert.Equal(await RemoteMainAsync(), (await _sandbox.GitAsync(repo.Path, "rev-parse", "origin/main")).Output);
        Assert.Equal(headBefore, (await _sandbox.GitAsync(repo.Path, "rev-parse", "main")).Output);
    }

    [Fact]
    public async Task SyncOneAsync_ShouldFetch_WhenHeadIsDetachedAndBranchIsConfigured()
    {
        var repo = await _sandbox.CloneAsync("work") with { Branch = "main" };
        await _sandbox.GitAsync(repo.Path, "checkout", "--detach");
        await _sandbox.PushUpstreamCommitsAsync(1);

        var result = await _syncer.SyncOneAsync(repo, Options, Token);

        Assert.Equal(new SyncResult(repo, SyncState.Fetched, "detached HEAD, not 'main': fetched only"), result);
        Assert.Equal(await RemoteMainAsync(), (await _sandbox.GitAsync(repo.Path, "rev-parse", "origin/main")).Output);
    }

    [Fact]
    public async Task SyncOneAsync_ShouldFail_WhenFetchFailsOnAnotherBranch()
    {
        var repo = await _sandbox.CloneAsync("work") with { Branch = "release" };
        await _sandbox.GitAsync(repo.Path, "remote", "set-url", "origin", Path.Join(_sandbox.Root, "missing.git"));

        var result = await _syncer.SyncOneAsync(repo, Options, Token);

        Assert.Equal(SyncState.Failed, result.State);
    }

    [Fact]
    public async Task SyncOneAsync_ShouldSwitchAndPull_WhenSwitchingFromAnotherBranch()
    {
        var repo = await _sandbox.CloneAsync("work") with { Branch = "main" };
        await _sandbox.GitAsync(repo.Path, "switch", "-c", "feature");
        await _sandbox.PushUpstreamCommitsAsync(2);

        var result = await _syncer.SyncOneAsync(repo, SwitchOptions, Token);

        Assert.Equal(SyncState.Updated, result.State);
        Assert.StartsWith("was on 'feature', switched to 'main': main: pulled 2 commit(s)", result.Message);
        Assert.Equal("main", await CurrentBranchAsync(repo));
        Assert.Equal(await RemoteMainAsync(), await _sandbox.HeadAsync(repo));
    }

    [Fact]
    public async Task SyncOneAsync_ShouldSwitchAndPull_WhenSwitchingFromDetachedHead()
    {
        var repo = await _sandbox.CloneAsync("work") with { Branch = "main" };
        await _sandbox.GitAsync(repo.Path, "checkout", "--detach");

        var result = await _syncer.SyncOneAsync(repo, SwitchOptions, Token);

        Assert.Equal(new SyncResult(repo, SyncState.UpToDate, "was detached HEAD, switched to 'main': main is up to date"), result);
        Assert.Equal("main", await CurrentBranchAsync(repo));
    }

    [Fact]
    public async Task SyncOneAsync_ShouldCreateLocalBranch_WhenSwitchingToBranchThatIsNewOnRemote()
    {
        var repo = await _sandbox.CloneAsync("work") with { Branch = "release" };
        await _sandbox.GitAsync(_sandbox.RemotePath, "branch", "release", "main");

        var result = await _syncer.SyncOneAsync(repo, SwitchOptions, Token);

        Assert.Equal(SyncState.UpToDate, result.State);
        Assert.Equal("release", await CurrentBranchAsync(repo));
    }

    [Fact]
    public async Task SyncOneAsync_ShouldStayOnBranchAndKeepChanges_WhenSwitchingWithUncommittedChanges()
    {
        var repo = await _sandbox.CloneAsync("work") with { Branch = "main" };
        await _sandbox.GitAsync(repo.Path, "switch", "-c", "feature");
        var file = Path.Join(repo.Path, "seed.txt");
        await File.WriteAllTextAsync(file, "local edit", Token);
        await _sandbox.PushUpstreamCommitsAsync(1);

        var result = await _syncer.SyncOneAsync(repo, SwitchOptions, Token);

        Assert.Equal(new SyncResult(repo, SyncState.Skipped, "on 'feature', not switched to 'main': uncommitted changes"), result);
        Assert.Equal("feature", await CurrentBranchAsync(repo));
        Assert.Equal("local edit", await File.ReadAllTextAsync(file, Token));
        Assert.Equal(await RemoteMainAsync(), (await _sandbox.GitAsync(repo.Path, "rev-parse", "origin/main")).Output);
    }

    [Fact]
    public async Task SyncOneAsync_ShouldFailAndStayOnBranch_WhenSwitchingToUnknownBranch()
    {
        var repo = await _sandbox.CloneAsync("work") with { Branch = "nope" };

        var result = await _syncer.SyncOneAsync(repo, SwitchOptions, Token);

        Assert.Equal(SyncState.Failed, result.State);
        Assert.StartsWith("on 'main', not switched to 'nope': fatal:", result.Message);
        Assert.Equal("main", await CurrentBranchAsync(repo));
    }

    [Fact]
    public async Task SyncOneAsync_ShouldFailWithoutMerging_WhenBranchHasDiverged()
    {
        var repo = await _sandbox.CloneAsync("work");
        await _sandbox.PushUpstreamCommitsAsync(1);
        await _sandbox.CommitAsync(repo, "local.txt");
        var headBefore = await _sandbox.HeadAsync(repo);

        var result = await _syncer.SyncOneAsync(repo, Options, Token);

        Assert.Equal(SyncState.Failed, result.State);
        Assert.StartsWith("fatal:", result.Message);
        Assert.Equal(headBefore, await _sandbox.HeadAsync(repo));
    }

    [Fact]
    public async Task SyncOneAsync_ShouldFail_WhenRemoteIsUnreachable()
    {
        var repo = await _sandbox.CloneAsync("work");
        await _sandbox.GitAsync(repo.Path, "remote", "set-url", "origin", Path.Join(_sandbox.Root, "missing.git"));

        var result = await _syncer.SyncOneAsync(repo, Options, Token);

        Assert.Equal(SyncState.Failed, result.State);
    }

    [Fact]
    public async Task SyncOneAsync_ShouldFail_WhenGitExecutableIsMissing()
    {
        var repo = await _sandbox.CloneAsync("work");
        var syncer = new RepoSyncer(new GitRunner("git-does-not-exist"));

        var result = await syncer.SyncOneAsync(repo, Options, Token);

        Assert.Equal(SyncState.Failed, result.State);
        Assert.Contains("git-does-not-exist", result.Message);
    }

    [Fact]
    public async Task SyncAsync_ShouldReturnResultsInInputOrderAndReportProgress_WhenSyncingInParallel()
    {
        IReadOnlyList<RepoEntry> repos =
        [
            await _sandbox.CloneAsync("first"),
            new RepoEntry { Name = "missing", Path = Path.Join(_sandbox.Root, "missing") },
            await _sandbox.CloneAsync("third"),
        ];
        await _sandbox.PushUpstreamCommitsAsync(1);
        var progress = new ConcurrentQueue<SyncResult>();

        var results = await _syncer.SyncAsync(repos, new SyncOptions(3, GitTimeout), progress.Enqueue, Token);

        Assert.Equal(repos, results.Select(result => result.Repo));
        Assert.Equal([SyncState.Updated, SyncState.Skipped, SyncState.Updated], results.Select(result => result.State));
        Assert.Equal(3, progress.Count(update => update.State == SyncState.Running));
        Assert.Equal(results.ToHashSet(), progress.Where(update => update.IsFinished).ToHashSet());
    }

    private async Task<string> CurrentBranchAsync(RepoEntry repo) =>
        (await _sandbox.GitAsync(repo.Path, "branch", "--show-current")).Output;

    private async Task<string> RemoteMainAsync() => (await _sandbox.GitAsync(_sandbox.RemotePath, "rev-parse", "main")).Output;
}
