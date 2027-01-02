using System.CommandLine;
using GitRepoSync.Cli;
using GitRepoSync.Core.Repos;
using GitRepoSync.Tests.Infrastructure;

namespace GitRepoSync.Tests.Cli;

public sealed class GrsCommandTests : IAsyncLifetime
{
    private GitSandbox _sandbox = null!;
    private string _configPath = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sandbox = await GitSandbox.CreateAsync();
        _configPath = Path.Join(_sandbox.Root, "config", "repos.json");
    }

    public ValueTask DisposeAsync()
    {
        _sandbox.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Add_ShouldSaveRepoAndListIt_WhenFolderExists()
    {
        var repo = await _sandbox.CloneAsync("my-repo");

        var add = await RunAsync("add", repo.Path, "--group", "work", "-g", "ui");
        var list = await RunAsync("list");

        Assert.Equal(0, add.ExitCode);
        Assert.Contains("Added 'my-repo'", add.Output);
        Assert.Equal(0, list.ExitCode);
        Assert.Contains("my-repo  work,ui", list.Output);
        Assert.Equal(["work", "ui"], (await new RepoListStore(_configPath).LoadAsync(Token)).Find("my-repo").Groups);
    }

    [Fact]
    public async Task Add_ShouldReturnInvalidInputAndKeepListEmpty_WhenFolderDoesNotExist()
    {
        var result = await RunAsync("add", Path.Join(_sandbox.Root, "nope"));

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("does not exist", result.Error);
        Assert.False(File.Exists(_configPath));
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("--recursive")]
    [InlineData("vendor", "--exclude-dir", "--recursive")]
    public async Task Scan_ShouldNotImportWhenAnExclusionNameIsMissing(params string[] flags)
    {
        var root = Path.Join(_sandbox.Root, "scan");
        await _sandbox.GitAsync(_sandbox.Root, "init", Path.Join(root, "repo"));

        var result = await RunAsync(["scan", root, "--exclude-dir", .. flags]);

        Assert.False(File.Exists(_configPath));
        if (flags[0] == "--help")
        {
            Assert.Contains("--exclude-dir", result.Output);
        }
        else
        {
            Assert.Equal(2, result.ExitCode);
        }
    }

    [Fact]
    public async Task Scan_ShouldExcludeWholeDirectoryNamesOnlyForThisRun()
    {
        var root = Path.Join(_sandbox.Root, "scan");
        var hidden = Path.Join(root, "nested", ".Worktrees", "checkout");
        var custom = Path.Join(root, "vendor");
        var kept = Path.Join(root, ".Worktrees-old", "app");
        foreach (var path in new[] { hidden, custom, kept })
        {
            await _sandbox.GitAsync(_sandbox.Root, "init", path);
        }

        var scan = await RunAsync("scan", root, "-r", "--exclude-dir", ".Worktrees", "--exclude-dir", "vendor");
        var store = new RepoListStore(_configPath);
        Assert.Equal(0, scan.ExitCode);
        Assert.Equal(kept, Assert.Single((await store.LoadAsync(Token)).Repos).Path);

        Assert.Equal(0, (await RunAsync("scan", root, "-r")).ExitCode);
        Assert.Equal([kept, hidden, custom], (await store.LoadAsync(Token)).Repos.Select(repo => repo.Path));
    }

    [Theory]
    [InlineData("--recursive")]
    [InlineData("-r")]
    public async Task Scan_ShouldAddChildRepositoriesAndExpandSearchWithRecursiveOption(string recursive)
    {
        var root = Path.Join(_sandbox.Root, "scan root");
        var direct = Path.Join(root, "repo");
        var deeper = Path.Join(direct, "nested", "repo");
        var worktree = Path.Join(root, "worktree");
        var bare = Path.Join(root, "bare.git");
        Directory.CreateDirectory(Path.Join(root, "ordinary", ".git"));
        await _sandbox.GitAsync(_sandbox.Root, "init", root);
        await _sandbox.GitAsync(_sandbox.Root, "clone", _sandbox.RemotePath, worktree);
        await _sandbox.GitAsync(worktree, "worktree", "add", "--detach", direct);
        Directory.CreateDirectory(Path.GetDirectoryName(deeper)!);
        await _sandbox.GitAsync(_sandbox.Root, "init", deeper);
        await _sandbox.GitAsync(_sandbox.Root, "init", "--bare", bare);

        var shallow = await RunAsync("scan", root);
        var store = new RepoListStore(_configPath);

        Assert.Equal(0, shallow.ExitCode);
        Assert.Equal([bare, direct, worktree], (await store.LoadAsync(Token)).Repos.Select(repo => repo.Path));
        await RunAsync("disable", "repo");

        var deep = await RunAsync("scan", root, recursive);
        var repeated = await RunAsync("scan", root, recursive);
        var list = await store.LoadAsync(Token);

        Assert.Equal(0, deep.ExitCode);
        Assert.Equal(0, repeated.ExitCode);
        Assert.Equal([bare, direct, worktree, deeper], list.Repos.Select(repo => repo.Path));
        Assert.False(list.Find("repo").Enabled);
        Assert.Equal(deeper, list.Find("repo-2").Path);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("projects", null, "--group", "projects")]
    [InlineData(null, "develop", "-b", "develop")]
    [InlineData("projects", "develop", "-g", "projects", "--branch", "develop")]
    public async Task Scan_ShouldApplyOptionsOnlyToNewRepositories(string? group, string? branch, params string[] options)
    {
        var root = Path.Join(_sandbox.Root, "scan");
        var existing = Path.Join(root, "existing");
        var first = Path.Join(root, "first");
        var second = Path.Join(root, "second");
        await _sandbox.GitAsync(_sandbox.Root, "init", existing);
        await _sandbox.GitAsync(_sandbox.Root, "init", first);
        await _sandbox.GitAsync(_sandbox.Root, "init", second);
        var add = await RunAsync("add", existing, "--name", "saved", "--group", "work", "--branch", "main");
        var store = new RepoListStore(_configPath);

        Assert.Equal(0, add.ExitCode);
        Assert.Equal(existing, Assert.Single((await store.LoadAsync(Token)).Repos).Path);

        var scan = await RunAsync(["scan", root, .. options]);
        var list = await store.LoadAsync(Token);

        Assert.Equal(0, scan.ExitCode);
        Assert.Equal([existing, first, second], list.Repos.Select(repo => repo.Path).Order(RepoPath.Comparer));
        var saved = list.Find("saved");
        Assert.Equal(["work"], saved.Groups);
        Assert.Equal("main", saved.Branch);
        Assert.All(list.Repos.Where(repo => repo.Path != existing), repo =>
        {
            Assert.Equal(group is null ? [] : [group], repo.Groups);
            Assert.Equal(branch, repo.Branch);
        });
    }

    [Fact]
    public async Task Scan_ShouldReturnInvalidInput_WhenFolderDoesNotExist()
    {
        var result = await RunAsync("scan", Path.Join(_sandbox.Root, "missing"), "-r");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("does not exist", result.Error);
        Assert.False(File.Exists(_configPath));
    }

    [Fact]
    public async Task Remove_ShouldReturnInvalidInput_WhenRepoIsUnknown()
    {
        var result = await RunAsync("remove", "unknown");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("No repo named or located at 'unknown'", result.Error);
    }

    [Fact]
    public async Task Remove_ShouldDropRepoButKeepFolder_WhenRepoIsListed()
    {
        var repo = await _sandbox.CloneAsync("my-repo");
        await RunAsync("add", repo.Path);

        var result = await RunAsync("rm", "my-repo");

        Assert.Equal(0, result.ExitCode);
        Assert.Empty((await new RepoListStore(_configPath).LoadAsync(Token)).Repos);
        Assert.True(Directory.Exists(repo.Path));
    }

    [Fact]
    public async Task GroupCommands_ShouldAddListAndRemoveGroups_WhenUsedTogether()
    {
        var first = await _sandbox.CloneAsync("first");
        var second = await _sandbox.CloneAsync("second");
        await RunAsync("add", first.Path, "-g", "work");
        await RunAsync("add", second.Path);

        var add = await RunAsync("group", "add", "second", "work", "daily");
        var listAfterAdd = await RunAsync("group", "list");
        var remove = await RunAsync("group", "remove", "first", "work");
        var listAfterRemove = await RunAsync("group", "ls");

        Assert.Equal(0, add.ExitCode);
        Assert.Equal(["daily  1 repo(s)", "work   2 repo(s)"], Lines(listAfterAdd.Output));
        Assert.Equal(0, remove.ExitCode);
        Assert.Equal(["daily  1 repo(s)", "work   1 repo(s)"], Lines(listAfterRemove.Output));
    }

    [Fact]
    public async Task Sync_ShouldUpdateEveryEnabledRepoAndReturnSuccess_WhenNoGroupIsGiven()
    {
        var first = await _sandbox.CloneAsync("first");
        var second = await _sandbox.CloneAsync("second");
        var disabled = await _sandbox.CloneAsync("disabled");
        await RunAsync("add", first.Path, "-g", "work");
        await RunAsync("add", second.Path);
        await RunAsync("add", disabled.Path);
        await RunAsync("disable", "disabled");
        var disabledHead = await _sandbox.HeadAsync(disabled);
        await _sandbox.PushUpstreamCommitsAsync(1);

        var result = await RunAsync("sync");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("2 updated, 0 fetched, 0 current, 0 skipped, 0 failed", result.Output);
        Assert.DoesNotContain("disabled", result.Output);
        Assert.Equal(disabledHead, await _sandbox.HeadAsync(disabled));
    }

    [Fact]
    public async Task Sync_ShouldOnlyTouchReposInGroup_WhenGroupIsGiven()
    {
        var work = await _sandbox.CloneAsync("work-repo");
        var home = await _sandbox.CloneAsync("home-repo");
        await RunAsync("add", work.Path, "-g", "work");
        await RunAsync("add", home.Path, "-g", "home");
        var homeHead = await _sandbox.HeadAsync(home);
        await _sandbox.PushUpstreamCommitsAsync(1);

        var result = await RunAsync("sync", "work", "--parallel", "1");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("updated  work-repo", result.Output);
        Assert.DoesNotContain("home-repo", result.Output);
        Assert.Equal(homeHead, await _sandbox.HeadAsync(home));
    }

    [Fact]
    public async Task Sync_ShouldPullOnConfiguredBranchAndFetchElsewhere_WhenBranchIsSet()
    {
        var onMain = await _sandbox.CloneAsync("on-main");
        var onFeature = await _sandbox.CloneAsync("on-feature");
        await _sandbox.GitAsync(onFeature.Path, "switch", "-c", "feature");
        await RunAsync("add", onMain.Path, "--branch", "main");
        await RunAsync("add", onFeature.Path, "-b", "main");
        var featureHead = await _sandbox.HeadAsync(onFeature);
        await _sandbox.PushUpstreamCommitsAsync(1);

        var result = await RunAsync("sync");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("fetched  on-feature  on 'feature', not 'main': fetched only", result.Output);
        Assert.Contains("1 updated, 1 fetched, 0 current, 0 skipped, 0 failed", result.Output);
        Assert.Equal(featureHead, await _sandbox.HeadAsync(onFeature));
    }

    [Theory]
    [InlineData("--force")]
    [InlineData("-f")]
    public async Task Sync_ShouldSwitchOnlyReposWithConfiguredBranch_WhenForced(string option)
    {
        var configured = await _sandbox.CloneAsync("configured");
        var unconfigured = await _sandbox.CloneAsync("unconfigured");
        await _sandbox.GitAsync(configured.Path, "switch", "-c", "feature");
        await _sandbox.GitAsync(unconfigured.Path, "switch", "-c", "feature");
        await RunAsync("add", configured.Path, "-b", "main");
        await RunAsync("add", unconfigured.Path);
        await _sandbox.PushUpstreamCommitsAsync(1);

        var result = await RunAsync("sync", option);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("1 updated, 0 fetched, 0 current, 1 skipped, 0 failed", result.Output);
        Assert.Equal("main", (await _sandbox.GitAsync(configured.Path, "branch", "--show-current")).Output);
        Assert.Equal("feature", (await _sandbox.GitAsync(unconfigured.Path, "branch", "--show-current")).Output);
    }

    [Fact]
    public async Task Branch_ShouldSetAndClearBranch_WhenRepoIsListed()
    {
        var repo = await _sandbox.CloneAsync("my-repo");
        await RunAsync("add", repo.Path);

        var set = await RunAsync("branch", "my-repo", "develop");
        var listAfterSet = await RunAsync("list");
        var clear = await RunAsync("branch", "my-repo", "--clear");

        Assert.Equal(0, set.ExitCode);
        Assert.Contains(Lines(listAfterSet.Output), line => line.StartsWith("my-repo") && line.Contains(" develop "));
        Assert.Equal(0, clear.ExitCode);
        Assert.Null((await new RepoListStore(_configPath).LoadAsync(Token)).Find("my-repo").Branch);
    }

    [Theory]
    [InlineData("branch", "my-repo")]
    [InlineData("branch", "my-repo", "main", "--clear")]
    public async Task Branch_ShouldReturnInvalidInput_WhenNeitherOrBothOfBranchAndClearAreGiven(params string[] args)
    {
        var repo = await _sandbox.CloneAsync("my-repo");
        await RunAsync("add", repo.Path, "-b", "main");

        var result = await RunAsync(args);

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("main", (await new RepoListStore(_configPath).LoadAsync(Token)).Find("my-repo").Branch);
    }

    [Fact]
    public async Task Sync_ShouldReturnSyncFailed_WhenAnyRepoFails()
    {
        var healthy = await _sandbox.CloneAsync("healthy");
        var diverged = await _sandbox.CloneAsync("diverged");
        await RunAsync("add", healthy.Path);
        await RunAsync("add", diverged.Path);
        await _sandbox.CommitAsync(diverged, "local.txt");
        await _sandbox.PushUpstreamCommitsAsync(1);

        var result = await RunAsync("sync");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("1 updated, 0 fetched, 0 current, 0 skipped, 1 failed", result.Output);
    }

    [Fact]
    public async Task Sync_ShouldReturnSuccess_WhenReposAreOnlySkipped()
    {
        await RunAsync("add", _sandbox.Root, "--name", "not-a-repo");

        var result = await RunAsync("sync");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("skipped  not-a-repo  not a git repository", result.Output);
    }

    [Fact]
    public async Task Sync_ShouldReturnInvalidInput_WhenGroupDoesNotExist()
    {
        var repo = await _sandbox.CloneAsync("my-repo");
        await RunAsync("add", repo.Path, "-g", "work");

        var result = await RunAsync("sync", "home");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("There is no group 'home'", result.Error);
    }

    [Theory]
    [InlineData("sync", "--parallel", "0")]
    [InlineData("sync", "--timeout", "0")]
    [InlineData("scan")]
    [InlineData("frobnicate")]
    public async Task Invoke_ShouldReturnInvalidInput_WhenArgumentsDoNotParse(params string[] args)
    {
        var result = await RunAsync(args);

        Assert.Equal(2, result.ExitCode);
    }

    [Fact]
    public async Task Sync_ShouldReportNothingToSync_WhenListIsEmpty()
    {
        var result = await RunAsync("sync");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Nothing to sync.", result.Output);
    }

    private static string[] Lines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private async Task<(int ExitCode, string Output, string Error)> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var configuration = new InvocationConfiguration { Output = output, Error = error };

        var exitCode = await GrsCommand.InvokeAsync([.. args, "--config", _configPath], configuration);

        return (exitCode, output.ToString(), error.ToString());
    }
}
