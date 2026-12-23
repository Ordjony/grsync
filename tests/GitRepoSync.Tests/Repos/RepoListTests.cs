using GitRepoSync.Core.Repos;

namespace GitRepoSync.Tests.Repos;

public sealed class RepoListTests
{
    private static readonly string Root = Path.Join(Path.GetTempPath(), "grs-list-tests");

    private static string At(string name) => Path.Join(Root, name);

    [Fact]
    public void Add_ShouldUseFolderNameAndNormalizedPath_WhenNameIsNotGiven()
    {
        var list = new RepoList().Add(At("my-repo") + Path.DirectorySeparatorChar);

        var repo = Assert.Single(list.Repos);
        Assert.Equal("my-repo", repo.Name);
        Assert.Equal(At("my-repo"), repo.Path);
        Assert.True(repo.Enabled);
    }

    [Fact]
    public void Add_ShouldDeduplicateGroupsIgnoringCase_WhenGroupsRepeat()
    {
        var list = new RepoList().Add(At("my-repo"), groups: ["Work", "work", " ui "]);

        Assert.Equal(["Work", "ui"], list.Repos[0].Groups);
    }

    [Fact]
    public void Add_ShouldThrow_WhenPathIsAlreadyListed()
    {
        var list = new RepoList().Add(At("my-repo"));

        var exception = Assert.Throws<RepoListException>(() => list.Add(At("my-repo"), name: "other"));

        Assert.Contains("already in the list as 'my-repo'", exception.Message);
    }

    [Fact]
    public void Add_ShouldThrow_WhenNameIsTakenIgnoringCase()
    {
        var list = new RepoList().Add(At("a/my-repo"));

        var exception = Assert.Throws<RepoListException>(() => list.Add(At("b/My-Repo")));

        Assert.Contains("--name", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("a,b")]
    public void Add_ShouldThrow_WhenGroupNameIsInvalid(string group)
    {
        Assert.Throws<RepoListException>(() => new RepoList().Add(At("my-repo"), groups: [group]));
    }

    [Fact]
    public void Find_ShouldMatchByPath_WhenNoNameMatches()
    {
        var list = new RepoList().Add(At("my-repo"), name: "ui");

        Assert.Equal("ui", list.Find(At("my-repo")).Name);
    }

    [Fact]
    public void Find_ShouldThrow_WhenNothingMatches()
    {
        Assert.Throws<RepoListException>(() => new RepoList().Find("nope"));
    }

    [Fact]
    public void Remove_ShouldDropOnlyThatRepo_WhenReferencedByName()
    {
        var list = new RepoList().Add(At("one")).Add(At("two"));

        var updated = list.Remove("ONE");

        Assert.Equal(["two"], updated.Repos.Select(repo => repo.Name));
    }

    [Fact]
    public void AddToGroups_ShouldAppendNewGroups_WhenRepoAlreadyHasSome()
    {
        var list = new RepoList().Add(At("one"), groups: ["work"]);

        var updated = list.AddToGroups("one", ["WORK", "daily"]);

        Assert.Equal(["work", "daily"], updated.Repos[0].Groups);
    }

    [Fact]
    public void RemoveFromGroup_ShouldRemoveGroupIgnoringCase_WhenRepoIsInIt()
    {
        var list = new RepoList().Add(At("one"), groups: ["work", "daily"]);

        var updated = list.RemoveFromGroup("one", "WORK");

        Assert.Equal(["daily"], updated.Repos[0].Groups);
    }

    [Fact]
    public void RemoveFromGroup_ShouldThrow_WhenRepoIsNotInGroup()
    {
        var list = new RepoList().Add(At("one"), groups: ["work"]);

        Assert.Throws<RepoListException>(() => list.RemoveFromGroup("one", "daily"));
    }

    [Fact]
    public void SetGroups_ShouldReplaceAllGroups_WhenGivenNewSet()
    {
        var list = new RepoList().Add(At("one"), groups: ["work", "daily"]);

        var updated = list.SetGroups("one", ["home"]);

        Assert.Equal(["home"], updated.Repos[0].Groups);
    }

    [Fact]
    public void Add_ShouldStoreTrimmedBranch_WhenBranchIsGiven()
    {
        var list = new RepoList().Add(At("one"), branch: " main ");

        Assert.Equal("main", list.Repos[0].Branch);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void SetBranch_ShouldClearBranch_WhenBranchIsBlank(string? branch)
    {
        var list = new RepoList().Add(At("one"), branch: "main");

        var updated = list.SetBranch("one", branch);

        Assert.Null(updated.Repos[0].Branch);
    }

    [Fact]
    public void SetBranch_ShouldThrow_WhenBranchContainsWhitespace()
    {
        var list = new RepoList().Add(At("one"));

        Assert.Throws<RepoListException>(() => list.SetBranch("one", "my branch"));
    }

    [Fact]
    public void Groups_ShouldListDistinctSortedGroups_WhenReposShareGroups()
    {
        var list = new RepoList()
            .Add(At("one"), groups: ["work", "daily"])
            .Add(At("two"), groups: ["Daily", "archive"]);

        Assert.Equal(["archive", "daily", "work"], list.Groups);
    }

    [Fact]
    public void SelectForSync_ShouldReturnAllEnabledRepos_WhenNoGroupIsGiven()
    {
        var list = new RepoList()
            .Add(At("one"), groups: ["work"])
            .Add(At("two"))
            .Add(At("three"), groups: ["work"])
            .SetEnabled("three", false);

        Assert.Equal(["one", "two"], list.SelectForSync(null).Select(repo => repo.Name));
    }

    [Fact]
    public void SelectForSync_ShouldReturnEnabledReposOfGroup_WhenGroupIsGiven()
    {
        var list = new RepoList()
            .Add(At("one"), groups: ["work"])
            .Add(At("two"), groups: ["home"])
            .Add(At("three"), groups: ["work"])
            .SetEnabled("three", false);

        Assert.Equal(["one"], list.SelectForSync("WORK").Select(repo => repo.Name));
    }

    [Fact]
    public void SelectForSync_ShouldThrow_WhenGroupDoesNotExist()
    {
        var list = new RepoList().Add(At("one"), groups: ["work"]);

        Assert.Throws<RepoListException>(() => list.SelectForSync("home"));
    }
}
