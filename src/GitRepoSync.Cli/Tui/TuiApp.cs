using GitRepoSync.Core.Repos;
using Terminal.Gui.App;

namespace GitRepoSync.Cli.Tui;

internal static class TuiApp
{
    public static int Run(RepoListStore store)
    {
        using IApplication app = Application.Create();
        app.Init();

        using var window = new MainWindow(app, store);
        app.Run(window);

        return ExitCodes.Success;
    }
}
