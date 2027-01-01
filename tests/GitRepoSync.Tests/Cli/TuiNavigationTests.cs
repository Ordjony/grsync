using System.Drawing;
using GitRepoSync.Cli.Tui;
using GitRepoSync.Core.Repos;
using GitRepoSync.Tests.Infrastructure;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoGroups_ShouldShowOnlyUngroupedRepos_AndStaySelectedAfterEdit(bool hasCustomGroup)
    {
        using var temp = new TempDirectory();
        var store = new RepoListStore(temp.Combine("repos.json"));
        var ct = TestContext.Current.CancellationToken;
        await store.UpdateAsync(list => list
            .Add(temp.Combine("unassigned"))
            .Add(temp.Combine("other"), groups: hasCustomGroup ? ["work"] : []), ct);
        using var app = Application.Create().Init(DriverRegistry.Names.ANSI);
        app.Screen = new Rectangle(0, 0, 80, 30);
        using var window = new MainWindow(app, store);
        var session = Assert.IsType<SessionToken>(app.Begin(window));
        try
        {
            var repos = Assert.IsType<ListView>(window.MostFocused);
            app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            var groups = Assert.IsType<ListView>(window.MostFocused);
            Assert.Equal(hasCustomGroup ? ["All repos", "No groups", "work"] : ["All repos", "No groups"],
                groups.Source!.ToList().Cast<string>());
            Assert.Equal(0, groups.SelectedItem);
            Assert.Equal(2, repos.Source!.Count);

            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            Assert.Equal(1, groups.SelectedItem);
            Assert.Equal(hasCustomGroup ? 1 : 2, repos.Source.Count);
            app.Keyboard.RaiseKeyDownEvent(new Key('/'));
            app.Keyboard.RaiseKeyDownEvent(Key.U);
            Assert.Contains("unassigned", Assert.Single(repos.Source.ToList().Cast<string>()));
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);

            app.Iteration += (_, _) =>
            {
                if (app.TopRunnableView is Dialog dialog)
                {
                    dialog.SubViews.OfType<TextField>().First().Text = "team";
                    dialog.Result = 1;
                    app.RequestStop(dialog);
                }
            };
            app.Keyboard.RaiseKeyDownEvent(Key.F3);

            Assert.Equal(1, groups.SelectedItem);
            if (hasCustomGroup)
            {
                Assert.Equal(0, repos.Source.Count);
                var details = window.SubViews.SelectMany(view => view.SubViews).OfType<Label>()
                    .Single(label => label.Id == MainWindow.DetailsId);
                Assert.Equal("No repos without groups.", details.Text);
            }
            else
            {
                Assert.Contains("other", Assert.Single(repos.Source.ToList().Cast<string>()));
            }
        }
        finally
        {
            app.End(session);
        }

        Assert.Equal(["team"], (await store.LoadAsync(ct)).Repos[0].Groups);
    }

    [Fact]
    public async Task RepoSearch_ShouldUpdateOnEachKey_WithinTheSelectedGroup()
    {
        using var temp = new TempDirectory();
        var store = new RepoListStore(temp.Combine("repos.json"));
        var ct = TestContext.Current.CancellationToken;
        await store.UpdateAsync(list => list
            .Add(temp.Combine("edge-api"), groups: ["work"])
            .Add(temp.Combine("core-edge-worker"), groups: ["work"])
            .Add(temp.Combine("EDGe-tools"))
            .Add(temp.Combine("edg-proxy"), groups: ["work"])
            .Add(temp.Combine("edge-path"), name: "billing", groups: ["work", "edge"])
            .Add(temp.Combine("events"), groups: ["work"]), ct);
        using var app = Application.Create().Init(DriverRegistry.Names.ANSI);
        app.Screen = new Rectangle(0, 0, 180, 30);
        using var window = new MainWindow(app, store);
        var session = Assert.IsType<SessionToken>(app.Begin(window));
        try
        {
            var repos = Assert.IsType<ListView>(window.MostFocused);
            var reposFrame = Assert.IsType<FrameView>(repos.SuperView);
            var toolbar = reposFrame.SubViews.Single(view => view.SubViews.Any(child => child.Id == MainWindow.RepoSearchId));
            var search = Assert.IsAssignableFrom<TextField>(toolbar.SubViews.Single(view => view.Id == MainWindow.RepoSearchId));
            app.LayoutAndDraw(true);
            Assert.False(toolbar.Visible);
            Assert.Equal(0, repos.Frame.Y);
            Assert.Matches(@"/\s+Search", app.ToString());
            Assert.DoesNotContain("Clear search", app.ToString());
            app.Keyboard.RaiseKeyDownEvent(Key.E); // Typing in the list does not start a search.
            Assert.Equal(6, repos.Source!.Count);
            var details = window.SubViews.SelectMany(view => view.SubViews).OfType<Label>().Single(label => label.Id == MainWindow.DetailsId);

            app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            app.Keyboard.RaiseKeyDownEvent(Key.End); // work
            Assert.Equal(5, repos.Source.Count);
            app.Keyboard.RaiseKeyDownEvent(new Key('/'));
            Assert.True(toolbar.Visible);
            Assert.Same(search, window.MostFocused);
            app.LayoutAndDraw(true);
            Assert.Equal(2, repos.Frame.Y);
            Assert.Matches(@"Switch pane[^\r\n]*Esc\s+Clear search[^\r\n]*Ctrl\+C\s+Quit", app.ToString());
            Assert.DoesNotMatch(@"/\s+Search", app.ToString());

            app.Keyboard.RaiseKeyDownEvent(Key.E);
            Assert.Equal("e", search.Text);
            Assert.Equal(4, repos.Source.Count);
            app.Keyboard.RaiseKeyDownEvent(Key.D);
            Assert.Equal(3, repos.Source.Count);
            app.Keyboard.RaiseKeyDownEvent(Key.G);
            Assert.Equal(3, repos.Source.Count);
            app.Keyboard.RaiseKeyDownEvent(Key.E.WithShift);
            Assert.Equal("edgE", search.Text);
            Assert.Equal(2, repos.Source.Count);
            Assert.Collection(repos.Source.ToList().Cast<string>(),
                row => Assert.Contains("edge-api", row),
                row => Assert.Contains("core-edge-worker", row));

            app.Keyboard.RaiseKeyDownEvent(Key.Backspace);
            Assert.Equal("edg", search.Text);
            Assert.Equal(3, repos.Source.Count);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorLeft);
            app.Keyboard.RaiseKeyDownEvent(Key.Space);
            app.Keyboard.RaiseKeyDownEvent(new Key('/'));
            Assert.Equal("ed /g", search.Text);
            Assert.Equal("Repos (0 selected, Space to mark)", reposFrame.Title);
            Assert.Equal(0, repos.Source.Count);
            Assert.Null(repos.SelectedItem);
            Assert.Equal("No repos match the search.", details.Text);

            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            Assert.Same(window, app.TopRunnableView);
            Assert.Empty(search.Text);
            Assert.False(toolbar.Visible);
            Assert.Same(repos, window.MostFocused);
            Assert.Equal(5, repos.Source.Count);

            app.Keyboard.RaiseKeyDownEvent(new Key('/'));
            app.Keyboard.RaiseKeyDownEvent(Key.B);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            Assert.Same(repos, window.MostFocused);
            Assert.False(toolbar.Visible);
            app.LayoutAndDraw(true);
            Assert.Equal(0, repos.Frame.Y);
            Assert.Contains("Repos (0 selected, Space to mark ‹/b›)", app.ToString());
            Assert.Matches(@"Esc\s+Clear search", app.ToString());
            Assert.DoesNotMatch(@"/\s+Search", app.ToString());
            Assert.Contains("billing", Assert.Single(repos.Source.ToList().Cast<string>()));

            app.Keyboard.RaiseKeyDownEvent(Key.Space);
            Assert.Equal("Repos (1 selected, Space to mark ‹/b›)", reposFrame.Title);
            app.Keyboard.RaiseKeyDownEvent(new Key('/'));
            Assert.Same(search, window.MostFocused);
            Assert.Equal("b", search.Text);
            Assert.Equal(0, search.SelectedLength);
            app.Keyboard.RaiseKeyDownEvent(Key.I);
            Assert.Equal("bi", search.Text);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            Assert.Equal("Repos (1 selected, Space to mark ‹/bi›)", reposFrame.Title);
            app.Keyboard.RaiseKeyDownEvent(new Key('/'));
            app.Keyboard.RaiseKeyDownEvent(Key.Backspace);
            Assert.Equal("Repos (1 selected, Space to mark)", reposFrame.Title);
            app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            Assert.Equal(MainWindow.GroupsListId, window.MostFocused?.Id);
            Assert.False(toolbar.Visible);
            Assert.Equal("Repos (1 selected, Space to mark ‹/b›)", reposFrame.Title);
            Assert.Single(repos.Source.ToList());
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            Assert.Equal(MainWindow.GroupsListId, window.MostFocused?.Id);
            Assert.Equal("Repos (1 selected, Space to mark)", reposFrame.Title);
            Assert.Equal(5, repos.Source.Count);
            app.LayoutAndDraw(true);
            Assert.Matches(@"/\s+Search", app.ToString());
            Assert.DoesNotContain("Clear search", app.ToString());
        }
        finally
        {
            app.End(session);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepoSearch_ShouldClearOnEnterWithoutMoreInput(bool reopenSearch)
    {
        using var temp = new TempDirectory();
        var store = new RepoListStore(temp.Combine("repos.json"));
        await store.UpdateAsync(list => list.Add(temp.Combine("billing")).Add(temp.Combine("edge")),
            TestContext.Current.CancellationToken);
        using var app = Application.Create().Init(DriverRegistry.Names.ANSI);
        using var window = new MainWindow(app, store);
        var session = Assert.IsType<SessionToken>(app.Begin(window));
        try
        {
            var repos = Assert.IsType<ListView>(window.MostFocused);
            var frame = Assert.IsType<FrameView>(repos.SuperView);
            app.Keyboard.RaiseKeyDownEvent(new Key('/'));
            var search = Assert.IsAssignableFrom<TextField>(window.MostFocused);
            app.Keyboard.RaiseKeyDownEvent(Key.B);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            Assert.Single(repos.Source!.ToList());
            Assert.Contains("‹/b›", frame.Title);

            if (reopenSearch)
            {
                app.Keyboard.RaiseKeyDownEvent(new Key('/'));
                Assert.Same(search, window.MostFocused);
                Assert.Equal("b", search.Text);
                Assert.Equal(0, search.SelectedLength);
            }

            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            Assert.Same(repos, window.MostFocused);
            Assert.False(search.SuperView!.Visible);
            Assert.Empty(search.Text);
            Assert.DoesNotContain("‹/b›", frame.Title);
            Assert.Equal(2, repos.Source.Count);
        }
        finally
        {
            app.End(session);
        }
    }

    [Theory]
    [InlineData(60)]
    [InlineData(80)]
    [InlineData(100)]
    [InlineData(120)]
    public async Task RepoSearch_ShouldRemainDiscoverableOnNarrowTerminals(int width)
    {
        using var temp = new TempDirectory();
        var store = new RepoListStore(temp.Combine("repos.json"));
        await store.UpdateAsync(list => list.Add(temp.Combine("edge-api")).Add(temp.Combine("billing")),
            TestContext.Current.CancellationToken);
        using var app = Application.Create().Init(DriverRegistry.Names.ANSI);
        app.Screen = new Rectangle(0, 0, width, 24);
        using var window = new MainWindow(app, store);
        var session = Assert.IsType<SessionToken>(app.Begin(window));
        try
        {
            app.LayoutAndDraw(true);
            Assert.Matches(@"/\s+Search[^\r\n]*Ctrl\+C\s+Quit", app.ToString());
            app.Keyboard.RaiseKeyDownEvent(new Key('/'));
            app.LayoutAndDraw(true);
            Assert.Matches(@"Esc\s+Clear search[^\r\n]*Ctrl\+C\s+Quit", app.ToString());
            app.Keyboard.RaiseKeyDownEvent(Key.E);
            app.Keyboard.RaiseKeyDownEvent(Key.D);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            app.LayoutAndDraw(true);
            Assert.Contains("‹/ed›", app.ToString());
            Assert.Matches(@"Esc\s+Clear search[^\r\n]*Ctrl\+C\s+Quit", app.ToString());

            app.Keyboard.RaiseKeyDownEvent(Key.F4);
            Assert.False((await store.LoadAsync(TestContext.Current.CancellationToken)).Repos[0].Enabled);
        }
        finally
        {
            app.End(session);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepoSearch_ShouldCloseButKeepFilter_WhenFocusLeavesEditor(bool focusGroups)
    {
        using var temp = new TempDirectory();
        var store = new RepoListStore(temp.Combine("repos.json"));
        await store.UpdateAsync(list => list.Add(temp.Combine("edge")).Add(temp.Combine("billing")),
            TestContext.Current.CancellationToken);
        using var app = Application.Create().Init(DriverRegistry.Names.ANSI);
        using var window = new MainWindow(app, store);
        var session = Assert.IsType<SessionToken>(app.Begin(window));
        try
        {
            var repos = Assert.IsType<ListView>(window.MostFocused);
            var groups = window.SubViews.SelectMany(view => view.SubViews).OfType<ListView>()
                .Single(view => view.Id == MainWindow.GroupsListId);
            app.Keyboard.RaiseKeyDownEvent(new Key('/'));
            var search = Assert.IsAssignableFrom<TextField>(window.MostFocused);
            app.Keyboard.RaiseKeyDownEvent(Key.E);
            if (focusGroups)
            {
                groups.SetFocus(); // Same focus transition as clicking the Groups pane.
            }
            else
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Tab.WithShift);
            }

            Assert.Same(focusGroups ? groups : repos, window.MostFocused);
            Assert.False(search.SuperView!.Visible);
            Assert.Single(repos.Source!.ToList());
        }
        finally
        {
            app.End(session);
        }
    }

    [Fact]
    public void RepoSearch_ShouldRenderLiteralQuery_AndLetBackspaceDeleteCombinedGrapheme()
    {
        using var temp = new TempDirectory();
        using var app = Application.Create().Init(DriverRegistry.Names.ANSI);
        app.Screen = new Rectangle(0, 0, 180, 30);
        using var window = new MainWindow(app, new RepoListStore(temp.Combine("repos.json")));
        var session = Assert.IsType<SessionToken>(app.Begin(window));
        try
        {
            app.Keyboard.RaiseKeyDownEvent(new Key('/'));
            var search = Assert.IsAssignableFrom<TextField>(window.MostFocused);
            app.Keyboard.RaiseKeyDownEvent(Key.E);
            app.Keyboard.RaiseKeyDownEvent(new Key('\u0301'));
            Assert.Equal("e\u0301", search.Text);
            app.Keyboard.RaiseKeyDownEvent(Key.Backspace);
            Assert.Empty(search.Text);

            app.Keyboard.RaiseKeyDownEvent(Key.A);
            app.Keyboard.RaiseKeyDownEvent(new Key('_'));
            app.Keyboard.RaiseKeyDownEvent(Key.B);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            app.LayoutAndDraw(true);
            Assert.Contains("‹/a_b›", app.ToString());
            Assert.Matches(@"Del(?:ete)?\s+Remove", app.ToString());

            app.Keyboard.RaiseKeyDownEvent(new Key('/'));
            app.LayoutAndDraw(true);
            Assert.DoesNotContain("Remove", app.ToString());
            app.Keyboard.RaiseKeyDownEvent(Key.Home);
            app.Keyboard.RaiseKeyDownEvent(Key.Delete);
            Assert.Equal("_b", search.Text);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorRight.WithShift);
            Assert.Equal(1, search.SelectedLength);
            app.Keyboard.RaiseKeyDownEvent(Key.C.WithCtrl);
            Assert.True(window.StopRequested);
        }
        finally
        {
            if (window.IsRunning)
            {
                app.End(session);
            }
        }
    }

    [Fact]
    public async Task RepoSearch_ShouldKeepHiddenMarksOutOfBulkActions()
    {
        using var temp = new TempDirectory();
        var store = new RepoListStore(temp.Combine("repos.json"));
        var ct = TestContext.Current.CancellationToken;
        await store.UpdateAsync(list => list
            .Add(temp.Combine("billing"))
            .Add(temp.Combine("edge-api"))
            .Add(temp.Combine("edge-worker")), ct);
        using var app = Application.Create().Init(DriverRegistry.Names.ANSI);
        using var window = new MainWindow(app, store);
        var session = Assert.IsType<SessionToken>(app.Begin(window));
        try
        {
            app.Keyboard.RaiseKeyDownEvent(Key.Space); // mark billing before it is hidden
            app.Keyboard.RaiseKeyDownEvent(new Key('/'));
            app.Keyboard.RaiseKeyDownEvent(Key.E);
            app.Keyboard.RaiseKeyDownEvent(Key.D);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            app.Keyboard.RaiseKeyDownEvent(Key.Space); // mark edge-api
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            app.Keyboard.RaiseKeyDownEvent(Key.Space); // mark edge-worker
            app.Keyboard.RaiseKeyDownEvent(Key.F4);
        }
        finally
        {
            app.End(session);
        }

        var repos = (await store.LoadAsync(ct)).Repos;
        Assert.Equal([true, false, false], repos.Select(repo => repo.Enabled));
    }

    [Fact]
    public async Task SyncGroup_ShouldTargetEnabledReposInSelectedGroup_RegardlessOfSearchOrMarks()
    {
        using var temp = new TempDirectory();
        var store = new RepoListStore(temp.Combine("repos.json"));
        var ct = TestContext.Current.CancellationToken;
        await store.UpdateAsync(list => list
            .Add(temp.Combine("billing"), groups: ["work"])
            .Add(temp.Combine("edge-api"), groups: ["work"])
            .Add(temp.Combine("edge-disabled"), groups: ["work"])
            .Add(temp.Combine("edge-tools"))
            .Add(temp.Combine("local"))
            .SetEnabled(temp.Combine("edge-disabled"), false), ct);
        using var app = Application.Create().Init(DriverRegistry.Names.ANSI);
        using var window = new MainWindow(app, store);
        var session = Assert.IsType<SessionToken>(app.Begin(window));
        try
        {
            app.Keyboard.RaiseKeyDownEvent(new Key('/'));
            app.Keyboard.RaiseKeyDownEvent(Key.E);
            app.Keyboard.RaiseKeyDownEvent(Key.D);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            app.Keyboard.RaiseKeyDownEvent(Key.Space); // mark edge-api; billing and local are hidden
            Assert.Equal(["billing", "edge-api", "edge-tools", "local"], window.GetGroupReposForSync().Select(repo => repo.Name));

            app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown); // No groups
            Assert.Equal(["edge-tools", "local"], window.GetGroupReposForSync().Select(repo => repo.Name));

            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown); // work
            Assert.Equal(["billing", "edge-api"], window.GetGroupReposForSync().Select(repo => repo.Name));
        }
        finally
        {
            app.End(session);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Quit_ShouldUseCtrlCInsteadOfEscape(bool focusGroups)
    {
        using var temp = new TempDirectory();
        using var app = Application.Create().Init(DriverRegistry.Names.ANSI);
        app.Screen = new Rectangle(0, 0, 180, 30);
        using var window = new MainWindow(app, new RepoListStore(temp.Combine("repos.json")));
        var session = Assert.IsType<SessionToken>(app.Begin(window));
        try
        {
            app.LayoutAndDraw(true);
            Assert.DoesNotContain("Backspace", app.ToString());
            Assert.Matches(@"F5\s+Sync group", app.ToString());
            Assert.DoesNotContain("Clear search", app.ToString());
            Assert.Matches(@"Switch pane[^\r\n]*/\s+Search[^\r\n]*Ctrl\+C\s+Quit", app.ToString());

            if (focusGroups)
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            }

            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            Assert.False(window.StopRequested);

            app.Keyboard.RaiseKeyDownEvent(Key.C.WithCtrl);
            Assert.True(window.StopRequested);
        }
        finally
        {
            if (window.IsRunning)
            {
                app.End(session);
            }
        }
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
