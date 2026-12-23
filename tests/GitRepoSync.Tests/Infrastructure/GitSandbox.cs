using GitRepoSync.Core.Git;
using GitRepoSync.Core.Repos;

namespace GitRepoSync.Tests.Infrastructure;

/// <summary>
/// A bare remote with one seed commit, plus helpers to clone it and push to it from elsewhere.
/// </summary>
public sealed class GitSandbox : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly TempDirectory _root = new();
    private readonly GitRunner _git = new();
    private readonly string _upstreamClone;

    private GitSandbox()
    {
        RemotePath = _root.Combine("remote.git");
        _upstreamClone = _root.Combine("upstream");
    }

    public string RemotePath { get; }

    public string Root => _root.Path;

    public static async Task<GitSandbox> CreateAsync()
    {
        var sandbox = new GitSandbox();
        await sandbox.GitAsync(sandbox.Root, "init", "--bare", "--initial-branch=main", sandbox.RemotePath);
        await sandbox.GitAsync(sandbox.Root, "clone", sandbox.RemotePath, sandbox._upstreamClone);
        await sandbox.CommitAsync(sandbox._upstreamClone, "seed.txt");
        await sandbox.GitAsync(sandbox._upstreamClone, "push", "origin", "HEAD:main");
        return sandbox;
    }

    public async Task<RepoEntry> CloneAsync(string name)
    {
        var path = _root.Combine(name);
        await GitAsync(Root, "clone", RemotePath, path);
        return new RepoEntry { Name = name, Path = path };
    }

    public async Task PushUpstreamCommitsAsync(int count)
    {
        await GitAsync(_upstreamClone, "pull", "--ff-only");
        for (var index = 0; index < count; index++)
        {
            await CommitAsync(_upstreamClone, $"upstream-{Guid.NewGuid():N}.txt");
        }

        await GitAsync(_upstreamClone, "push", "origin", "HEAD:main");
    }

    public Task CommitAsync(RepoEntry repo, string fileName) => CommitAsync(repo.Path, fileName);

    public async Task<string> HeadAsync(RepoEntry repo) => (await GitAsync(repo.Path, "rev-parse", "HEAD")).Output;

    public async Task<GitResult> GitAsync(string workingDirectory, params string[] arguments)
    {
        var result = await _git.RunAsync(
            workingDirectory,
            ["-c", "user.name=grs-tests", "-c", "user.email=grs-tests@example.invalid", "-c", "commit.gpgsign=false", .. arguments],
            Timeout);

        Assert.True(result.Succeeded, $"git {string.Join(' ', arguments)} failed: {result.Error}");
        return result;
    }

    public void Dispose() => _root.Dispose();

    private async Task CommitAsync(string repoPath, string fileName)
    {
        await File.WriteAllTextAsync(Path.Join(repoPath, fileName), Guid.NewGuid().ToString());
        await GitAsync(repoPath, "add", fileName);
        await GitAsync(repoPath, "commit", "-m", $"Add {fileName}");
    }
}
