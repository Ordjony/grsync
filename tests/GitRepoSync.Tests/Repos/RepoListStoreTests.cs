using System.Text.RegularExpressions;
using GitRepoSync.Core.Repos;
using GitRepoSync.Tests.Infrastructure;

namespace GitRepoSync.Tests.Repos;

public sealed class RepoListStoreTests : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly RepoListStore _store;

    public RepoListStoreTests() => _store = new RepoListStore(_directory.Combine("config", "repos.json"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task LoadAsync_ShouldReturnEmptyList_WhenFileDoesNotExist()
    {
        var list = await _store.LoadAsync(Token);

        Assert.Empty(list.Repos);
        Assert.False(File.Exists(_store.FilePath));
    }

    [Fact]
    public async Task UpdateAsync_ShouldPersistEntries_WhenLoadedAgain()
    {
        var repoPath = _directory.Combine("my-repo");

        await _store.UpdateAsync(list => list.Add(repoPath, groups: ["work", "ui"]).SetEnabled("my-repo", false), Token);

        var reloaded = await new RepoListStore(_store.FilePath).LoadAsync(Token);
        var repo = Assert.Single(reloaded.Repos);
        Assert.Equal("my-repo", repo.Name);
        Assert.Equal(RepoPath.Normalize(repoPath), repo.Path);
        Assert.Equal(["work", "ui"], repo.Groups);
        Assert.False(repo.Enabled);
    }

    [Fact]
    public async Task UpdateAsync_ShouldWriteCamelCaseJsonWithoutTemporaryFiles_WhenSaved()
    {
        await _store.UpdateAsync(list => list.Add(_directory.Combine("my-repo"), groups: ["work"]), Token);

        var json = await File.ReadAllTextAsync(_store.FilePath, Token);
        Assert.Contains("\"repos\"", json);
        Assert.Contains("\"enabled\": true", json);
        Assert.DoesNotContain("\"Groups\"", json);
        Assert.False(File.Exists(_store.FilePath + ".tmp"));
    }

    [Fact]
    public async Task UpdateAsync_ShouldWriteBranchOnlyForReposThatHaveOne_WhenSaved()
    {
        await _store.UpdateAsync(list => list.Add(_directory.Combine("any-branch")).Add(_directory.Combine("main-only"), branch: "main"), Token);

        var json = await File.ReadAllTextAsync(_store.FilePath, Token);
        var reloaded = await new RepoListStore(_store.FilePath).LoadAsync(Token);
        Assert.Single(Regex.Matches(json, "\"branch\""));
        Assert.Equal([null, "main"], reloaded.Repos.Select(repo => repo.Branch));
    }

    [Fact]
    public async Task UpdateAsync_ShouldKeepEntriesAddedByAnotherWriter_WhenFileChangedAfterLoad()
    {
        var staleView = await _store.LoadAsync(Token);
        await new RepoListStore(_store.FilePath).UpdateAsync(list => list.Add(_directory.Combine("added-elsewhere")), Token);

        await _store.UpdateAsync(list => list.Add(_directory.Combine("added-here")), Token);

        var names = (await _store.LoadAsync(Token)).Repos.Select(repo => repo.Name);
        Assert.Empty(staleView.Repos);
        Assert.Equal(["added-elsewhere", "added-here"], names);
    }

    [Fact]
    public async Task UpdateAsync_ShouldKeepEveryChange_WhenCalledConcurrently()
    {
        var updates = Enumerable.Range(0, 20)
            .Select(index => Task.Run(
                () => new RepoListStore(_store.FilePath).UpdateAsync(list => list.Add(_directory.Combine($"repo-{index:00}")), Token),
                Token));

        await Task.WhenAll(updates);

        Assert.Equal(20, (await _store.LoadAsync(Token)).Repos.Count);
    }

    [Fact]
    public async Task UpdateAsync_ShouldLeaveFileUnchanged_WhenChangeThrows()
    {
        await _store.UpdateAsync(list => list.Add(_directory.Combine("my-repo")), Token);
        var before = await File.ReadAllTextAsync(_store.FilePath, Token);

        await Assert.ThrowsAsync<RepoListException>(() => _store.UpdateAsync(list => list.Add(_directory.Combine("my-repo")), Token));

        Assert.Equal(before, await File.ReadAllTextAsync(_store.FilePath, Token));
    }

    [Fact]
    public async Task LoadAsync_ShouldApplyDefaults_WhenFileIsHandEditedWithCommentsAndOmittedFields()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_store.FilePath)!);
        await File.WriteAllTextAsync(_store.FilePath, """
            {
              // added by hand
              "repos": [
                { "name": "dotfiles", "path": "/home/me/dotfiles", },
                { "name": "notes", "path": "/home/me/notes", "groups": null },
              ],
            }
            """, Token);

        var repos = (await _store.LoadAsync(Token)).Repos;

        Assert.Equal(["dotfiles", "notes"], repos.Select(repo => repo.Name));
        Assert.All(repos, repo => Assert.Empty(repo.Groups));
        Assert.All(repos, repo => Assert.True(repo.Enabled));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{ "repos": [ { "path": "/missing/name" } ] }""")]
    [InlineData("""{ "repos": [ { "name": null, "path": "/x" } ] }""")]
    public async Task LoadAsync_ShouldThrowWithFilePath_WhenFileIsInvalid(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_store.FilePath)!);
        await File.WriteAllTextAsync(_store.FilePath, content, Token);

        var exception = await Assert.ThrowsAsync<RepoListException>(() => _store.LoadAsync(Token));

        Assert.Contains(_store.FilePath, exception.Message);
    }
}
