using System.Collections.ObjectModel;
using GitRepoSync.Cli.Commands;
using GitRepoSync.Core.Git;
using GitRepoSync.Core.Repos;
using GitRepoSync.Core.Sync;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace GitRepoSync.Cli.Tui;

internal sealed class MainWindow : Window
{
    internal const string GroupsListId = "groups-list";
    internal const string ReposListId = "repos-list";

    private const string AllReposLabel = "All repos";
    private const int DetailsHeight = 7;

    private readonly IApplication _app;
    private readonly RepoListStore _store;
    private readonly RepoSyncer _syncer = new(new GitRunner());
    private readonly Dictionary<string, SyncResult> _syncResults = new(RepoPath.Comparer);

    private readonly ObservableCollection<string> _groupItems = [];
    private readonly ObservableCollection<string> _repoItems = [];
    private readonly ListView _groupsView = new() { Id = GroupsListId, Width = Dim.Fill(), Height = Dim.Fill() };
    private readonly ListView _reposView = new() { Id = ReposListId, Width = Dim.Fill(), Height = Dim.Fill() };
    private readonly Label _details = new() { Width = Dim.Fill(), Height = Dim.Fill() };

    private RepoList _list = new();
    private IReadOnlyList<RepoEntry> _visibleRepos = [];
    private bool _syncing;

    public MainWindow(IApplication app, RepoListStore store)
    {
        _app = app;
        _store = store;

        var groupsFrame = new FrameView
        {
            Title = "Groups",
            Width = 24,
            Height = Dim.Fill(Dim.Absolute(DetailsHeight + 1)),
        };
        groupsFrame.Add(_groupsView);

        var reposFrame = new FrameView
        {
            Title = "Repos",
            X = Pos.Right(groupsFrame),
            Width = Dim.Fill(),
            Height = Dim.Fill(Dim.Absolute(DetailsHeight + 1)),
        };
        reposFrame.Add(_reposView);

        var detailsFrame = new FrameView
        {
            Title = "Details",
            Y = Pos.Bottom(groupsFrame),
            Width = Dim.Fill(),
            Height = DetailsHeight,
        };
        detailsFrame.Add(_details);

        _groupsView.SetSource(_groupItems);
        _reposView.SetSource(_repoItems);
        _groupsView.ValueChanged += (_, _) => RefreshRepos();
        _reposView.ValueChanged += (_, _) => RefreshDetails();

        Add(groupsFrame, reposFrame, detailsFrame, CreateStatusBar());

        Reload();
        UpdateTitle();
        _reposView.SetFocus();
    }

    private string? SelectedGroup => _groupsView.SelectedItem is > 0 and var index && index < _groupItems.Count
        ? _groupItems[index]
        : null;

    private RepoEntry? SelectedRepo => _reposView.SelectedItem is { } index && index >= 0 && index < _visibleRepos.Count
        ? _visibleRepos[index]
        : null;

    private StatusBar CreateStatusBar() => new(
    [
        AppShortcut(Key.F2, "Add", ShowAddDialog),
        AppShortcut(Key.F3, "Edit", ShowEditDialog),
        AppShortcut(Key.F4, "On/Off", ToggleSelected),
        AppShortcut(Key.F5, "Sync group", SyncSelectedGroup),
        AppShortcut(Key.F6, "Sync repo", SyncSelectedRepo),
        AppShortcut(Key.Delete, "Remove", RemoveSelected),
        new(Key.Tab, "Switch pane", SwitchPane),
        new(Key.Esc, "Quit", () => _app.RequestStop(this)),
    ]);

    protected override bool OnKeyDown(Key key)
    {
        if (ReferenceEquals(_app.TopRunnableView, this) && key == Key.Tab)
        {
            SwitchPane();
            return true;
        }

        return base.OnKeyDown(key);
    }

    private void SwitchPane()
    {
        var target = _reposView.HasFocus ? _groupsView : _reposView;
        target.SetFocus();
    }

    private Shortcut AppShortcut(Key key, string title, Action action) =>
        new(key, title, () => RunWhenOnTop(action)) { BindKeyToApplication = true };

    private void RunWhenOnTop(Action action)
    {
        if (ReferenceEquals(_app.TopRunnableView, this))
        {
            action();
        }
    }

    // Blocking on the UI thread is safe only off its synchronization context, hence Task.Run.
    private static T RunBlocking<T>(Func<Task<T>> operation) => Task.Run(operation).GetAwaiter().GetResult();

    private void Reload()
    {
        try
        {
            _list = RunBlocking(() => _store.LoadAsync());
        }
        catch (RepoListException exception)
        {
            ShowError(exception.Message);
        }

        RefreshGroups();
    }

    private void RefreshGroups()
    {
        var selected = SelectedGroup;

        _groupItems.Clear();
        _groupItems.Add(AllReposLabel);
        foreach (var group in _list.Groups)
        {
            _groupItems.Add(group);
        }

        var index = selected is null ? 0 : _groupItems.IndexOf(selected);
        _groupsView.SelectedItem = Math.Max(0, index);
        RefreshRepos();
    }

    private void RefreshRepos()
    {
        var selectedPath = SelectedRepo?.Path;
        var group = SelectedGroup;

        _visibleRepos = _list.Repos.Where(repo => group is null || repo.IsInGroup(group)).ToList();
        var nameWidth = _visibleRepos.Select(repo => repo.Name.Length).DefaultIfEmpty(4).Max();

        _repoItems.Clear();
        foreach (var repo in _visibleRepos)
        {
            _repoItems.Add(FormatRepoLine(repo, nameWidth));
        }

        var index = _visibleRepos.ToList().FindIndex(repo => RepoPath.Comparer.Equals(repo.Path, selectedPath));
        _reposView.SelectedItem = _visibleRepos.Count == 0 ? null : Math.Max(0, index);
        RefreshDetails();
    }

    private string FormatRepoLine(RepoEntry repo, int nameWidth)
    {
        var enabled = repo.Enabled ? "on " : "off";
        var state = _syncResults.TryGetValue(repo.Path, out var result)
            ? $"{SyncResultPrinter.Label(result.State),-7}  {result.Message}"
            : string.Empty;

        return $"{enabled}  {repo.Name.PadRight(nameWidth)}  {state}";
    }

    private void RefreshDetails()
    {
        if (SelectedRepo is not { } repo)
        {
            _details.Text = _list.Repos.Count == 0
                ? $"No repos yet. Press F2 to add one.\nList file: {_store.FilePath}"
                : "No repos in this group.";
            return;
        }

        var lastSync = _syncResults.TryGetValue(repo.Path, out var result)
            ? $"{SyncResultPrinter.Label(result.State)}: {result.Message}"
            : "not synced in this session";

        _details.Text = $"Path:   {repo.Path}\n"
            + $"Groups: {(repo.Groups.Count == 0 ? "(none)" : string.Join(", ", repo.Groups))}\n"
            + $"Branch: {(repo.Branch is null ? "any (pulls whatever is checked out)" : $"{repo.Branch} (other branches are only fetched)")}\n"
            + $"Sync:   {(repo.Enabled ? "enabled" : "disabled")}\n"
            + $"Last:   {lastSync}";
    }

    private void UpdateTitle() =>
        Title = $"grsync — {_store.FilePath}{(_syncing ? "  [syncing…]" : string.Empty)}";

    private void Mutate(Func<RepoList, RepoList> change)
    {
        try
        {
            _list = RunBlocking(() => _store.UpdateAsync(change));
        }
        catch (RepoListException exception)
        {
            ShowError(exception.Message);
            Reload();
            return;
        }

        RefreshGroups();
    }

    private void ShowAddDialog()
    {
        var dialog = new RepoFormDialog(_app, "Add repo", path: string.Empty, name: string.Empty, groups: SelectedGroup ?? string.Empty, branch: string.Empty);
        if (dialog.Run() is not { } values)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(values.Path) || !Directory.Exists(RepoPath.Normalize(values.Path)))
        {
            ShowError($"Folder '{values.Path}' does not exist.");
            return;
        }

        Mutate(list => list.Add(values.Path, values.Name, values.Groups, values.Branch));
    }

    private void ShowEditDialog()
    {
        if (SelectedRepo is not { } repo)
        {
            return;
        }

        var dialog = new RepoFormDialog(_app, $"Edit {repo.Name}", path: null, name: null, groups: string.Join(' ', repo.Groups), branch: repo.Branch ?? string.Empty);
        if (dialog.Run() is { } values)
        {
            Mutate(list => list.SetGroups(repo.Path, values.Groups).SetBranch(repo.Path, values.Branch));
        }
    }

    private void ToggleSelected()
    {
        if (SelectedRepo is { } repo)
        {
            Mutate(list => list.SetEnabled(repo.Path, !repo.Enabled));
        }
    }

    private void RemoveSelected()
    {
        if (SelectedRepo is not { } repo)
        {
            return;
        }

        var answer = MessageBox.Query(_app, "Remove repo", $"Remove '{repo.Name}' from the list?\nThe folder itself is not deleted.", "_Cancel", "_Remove");
        if (answer == 1)
        {
            Mutate(list => list.Remove(repo.Path));
        }
    }

    private void SyncSelectedGroup() => StartSync(_list.SelectForSync(SelectedGroup));

    private void SyncSelectedRepo()
    {
        if (SelectedRepo is { } repo)
        {
            StartSync([repo]);
        }
    }

    private void StartSync(IReadOnlyList<RepoEntry> repos)
    {
        if (_syncing || repos.Count == 0)
        {
            return;
        }

        _syncing = true;
        UpdateTitle();

        _ = Task.Run(async () =>
        {
            try
            {
                await _syncer.SyncAsync(repos, SyncOptions.Default, result => _app.Invoke(() => ShowSyncResult(result)));
            }
            catch (Exception exception)
            {
                _app.Invoke(() => ShowError(exception.Message));
            }
            finally
            {
                _app.Invoke(() =>
                {
                    _syncing = false;
                    UpdateTitle();
                });
            }
        });
    }

    private void ShowSyncResult(SyncResult result)
    {
        _syncResults[result.Repo.Path] = result;
        RefreshRepos();
    }

    private void ShowError(string message) => MessageBox.ErrorQuery(_app, "grsync", message, "_Ok");
}
