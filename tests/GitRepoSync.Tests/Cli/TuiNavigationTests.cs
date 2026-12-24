using System.Drawing;
using GitRepoSync.Cli.Tui;
using GitRepoSync.Core.Repos;
using GitRepoSync.Tests.Infrastructure;
using Terminal.Gui.App;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace GitRepoSync.Tests.Cli;

public sealed class TuiNavigationTests
{
    [Fact]
    public async Task Space_ShouldMarkAndUnmarkRepos_ForBulkToggle()
    {
        using var temp = new TempDirectory();
        var store = new RepoListStore(temp.Combine("repos.json"));
        var ct = TestContext.Current.CancellationToken;
        await store.UpdateAsync(list => list.Add(temp.Combine("a")).Add(temp.Combine("b")).Add(temp.Combine("c")), ct);
        using var app = Application.Create().Init(DriverRegistry.Names.ANSI);
        using var window = new MainWindow(app, store);
        var session = Assert.IsType<SessionToken>(app.Begin(window));
        try
        {
            app.Keyboard.RaiseKeyDownEvent(Key.Space); // a
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            app.Keyboard.RaiseKeyDownEvent(Key.Space); // b
            app.Keyboard.RaiseKeyDownEvent(Key.Space); // unmark b
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            app.Keyboard.RaiseKeyDownEvent(Key.Space); // c
            app.Keyboard.RaiseKeyDownEvent(Key.F4);

            var repos = (await store.LoadAsync(ct)).Repos;
            Assert.Equal([false, true, false], repos.Select(repo => repo.Enabled));

            app.Keyboard.RaiseKeyDownEvent(Key.F4);
            repos = (await store.LoadAsync(ct)).Repos;
            Assert.All(repos, repo => Assert.True(repo.Enabled));
        }
        finally
        {
            app.End(session);
        }
    }

    [Theory]
    [InlineData(true, "", "main", "develop")]
    [InlineData(true, "release", "release", "release")]
    [InlineData(false, "release", "main", "develop")]
    public async Task BulkEdit_ShouldApplyChangesAndClearMarks_OnlyWhenConfirmed(bool confirm, string branch, string expectedA, string expectedB)
    {
        using var temp = new TempDirectory();
        var store = new RepoListStore(temp.Combine("repos.json"));
        var ct = TestContext.Current.CancellationToken;
        await store.UpdateAsync(list => list
            .Add(temp.Combine("a"), groups: ["work"], branch: "main")
            .Add(temp.Combine("b"), branch: "develop")
            .Add(temp.Combine("c")), ct);
        using var app = Application.Create().Init(DriverRegistry.Names.ANSI);
        using var window = new MainWindow(app, store);
        var session = Assert.IsType<SessionToken>(app.Begin(window));
        try
        {
            app.Keyboard.RaiseKeyDownEvent(Key.Space);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            app.Keyboard.RaiseKeyDownEvent(Key.Space);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown); // c is focused but not marked
            var dialogOpened = false;
            app.Iteration += (_, _) =>
            {
                if (app.TopRunnableView is Dialog dialog)
                {
                    dialogOpened = true;
                    var fields = dialog.SubViews.OfType<TextField>().ToArray();
                    fields[0].Text = "team";
                    fields[1].Text = branch;
                    dialog.Result = confirm ? 1 : 0;
                    app.RequestStop(dialog);
                }
            };
            app.Keyboard.RaiseKeyDownEvent(Key.F3);
            Assert.True(dialogOpened);
            app.Keyboard.RaiseKeyDownEvent(Key.F4); // toggles c on save, or the marked a and b on cancel
        }
        finally
        {
            app.End(session);
        }

        var repos = (await store.LoadAsync(ct)).Repos;
        Assert.Equal(confirm ? ["work", "team"] : ["work"], repos[0].Groups);
        Assert.Equal(confirm ? ["team"] : [], repos[1].Groups);
        Assert.Empty(repos[2].Groups);
        Assert.Equal([expectedA, expectedB, null], repos.Select(repo => repo.Branch));
        Assert.Equal([confirm, confirm, !confirm], repos.Select(repo => repo.Enabled));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BulkRemove_ShouldOnlyUnregisterMarkedRepos_WhenConfirmed(bool confirm)
    {
        using var temp = new TempDirectory();
        var store = new RepoListStore(temp.Combine("repos.json"));
        var ct = TestContext.Current.CancellationToken;
        var folders = new[] { "a", "b", "c" }.Select(name => Directory.CreateDirectory(temp.Combine(name))).ToArray();
        await store.UpdateAsync(list => folders.Aggregate(list, (current, folder) => current.Add(folder.FullName)), ct);
        using var app = Application.Create().Init(DriverRegistry.Names.ANSI);
        // The confirmation dialog wraps text; CI may not provide usable console dimensions.
        app.Screen = new Rectangle(0, 0, 100, 30);
        using var window = new MainWindow(app, store);
        var session = Assert.IsType<SessionToken>(app.Begin(window));
        try
        {
            app.Keyboard.RaiseKeyDownEvent(Key.Space);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            app.Keyboard.RaiseKeyDownEvent(Key.Space);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            var dialogOpened = false;
            app.Iteration += (_, _) =>
            {
                if (app.TopRunnableView is Dialog dialog)
                {
                    dialogOpened = true;
                    dialog.Result = confirm ? 1 : 0;
                    app.RequestStop(dialog);
                }
            };
            app.Keyboard.RaiseKeyDownEvent(Key.Delete);
            Assert.True(dialogOpened);
        }
        finally
        {
            app.End(session);
        }

        var repos = (await store.LoadAsync(ct)).Repos;
        Assert.Equal(confirm ? ["c"] : ["a", "b", "c"], repos.Select(repo => repo.Name));
        Assert.All(folders, folder => Assert.True(Directory.Exists(folder.FullName)));
    }

    [Fact]
    public void Tab_ShouldSwitchFocusBetweenReposAndGroups()
    {
        using var temp = new TempDirectory();
        using var app = Application.Create().Init(DriverRegistry.Names.ANSI);
        using var window = new MainWindow(app, new RepoListStore(temp.Combine("repos.json")));
        var session = Assert.IsType<SessionToken>(app.Begin(window));
        try
        {
            Assert.Equal(MainWindow.ReposListId, window.MostFocused?.Id);

            app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            Assert.Equal(MainWindow.GroupsListId, window.MostFocused?.Id);

            app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            Assert.Equal(MainWindow.ReposListId, window.MostFocused?.Id);
        }
        finally
        {
            app.End(session);
        }
    }
}
