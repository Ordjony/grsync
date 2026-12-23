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
    public void Tab_ShouldSwitchFocusBetweenReposAndGroups()
    {
        using var temp = new TempDirectory();
        using var app = Application.Create().Init(DriverRegistry.Names.ANSI);
        using var window = new MainWindow(app, new RepoListStore(temp.Combine("repos.json")));
        var session = Assert.IsType<SessionToken>(app.Begin(window));
        try
        {
            AssertFocusedPane(window, "Repos");

            app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            AssertFocusedPane(window, "Groups");

            app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            AssertFocusedPane(window, "Repos");
        }
        finally
        {
            app.End(session);
        }
    }

    private static void AssertFocusedPane(MainWindow window, string title)
    {
        var list = Assert.IsType<ListView>(window.MostFocused);
        var pane = Assert.IsType<FrameView>(list.SuperView);
        Assert.Equal(title, pane.Title);
    }
}
