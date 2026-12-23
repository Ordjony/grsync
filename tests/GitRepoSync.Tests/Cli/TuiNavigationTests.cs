using GitRepoSync.Cli.Tui;
using GitRepoSync.Core.Repos;
using GitRepoSync.Tests.Infrastructure;
using Terminal.Gui.App;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;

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
