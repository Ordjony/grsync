using System.Collections.ObjectModel;
using System.Text;
using GitRepoSync.Cli.Commands;
using GitRepoSync.Core.Git;
using GitRepoSync.Core.Repos;
using GitRepoSync.Core.Sync;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.Text;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace GitRepoSync.Cli.Tui;

internal sealed class MainWindow : Window
{
    internal const string GroupsListId = "groups-list";
    internal const string ReposListId = "repos-list";
    internal const string RepoSearchId = "repo-search";
    internal const string DetailsId = "repo-details";

    private const string AllReposLabel = "All repos";
    private const string NoGroupsLabel = "No groups";
    private const int NoGroupsIndex = 1;
    private const int DetailsHeight = 7;
    private const int FullFooterWidth = 120;
    private static readonly Key SearchKey = new('/');
    private static readonly Terminal.Gui.Drawing.Attribute MarkedRow = new(ColorName16.Black, ColorName16.Cyan);
    private static readonly Terminal.Gui.Drawing.Attribute FocusedMarkedRow = new(ColorName16.Black, ColorName16.BrightCyan);

    private readonly IApplication _app;
    private readonly RepoListStore _store;
    private readonly RepoSyncer _syncer = new(new GitRunner());
    private readonly Dictionary<string, SyncResult> _syncResults = new(RepoPath.Comparer);

    private readonly ObservableCollection<string> _groupItems = [];
    private readonly ObservableCollection<string> _repoItems = [];
    private readonly HashSet<string> _markedPaths = new(RepoPath.Comparer);
    private readonly FrameView _reposFrame;
    private readonly StatusBar _statusBar;
    private readonly Shortcut _searchShortcut;
    private readonly View _searchPanel = new() { Width = Dim.Fill(), Height = 2, Visible = false, CanFocus = true };
    private readonly RepoSearchField _repoSearch = new() { Id = RepoSearchId, X = 3, Width = Dim.Fill(), Height = 1 };
    private readonly ListView _groupsView = new() { Id = GroupsListId, Width = Dim.Fill(), Height = Dim.Fill() };
    private readonly ListView _reposView = new() { Id = ReposListId, Width = Dim.Fill(), Height = Dim.Fill(), KeystrokeNavigator = null };
    private readonly Label _details = new() { Id = DetailsId, Width = Dim.Fill(), Height = Dim.Fill() };

    private RepoList _list = new();
    private IReadOnlyList<RepoEntry> _visibleRepos = [];
    private bool _syncing;
    private bool _refreshingGroups;
    private bool _searchEdited;
    private int _repoNameWidth;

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

        _reposFrame = new FrameView
        {
            X = Pos.Right(groupsFrame),
            HotKeySpecifier = new Rune('\uffff'), // Treat underscores in the query as literal text.
            Width = Dim.Fill(),
            Height = Dim.Fill(Dim.Absolute(DetailsHeight + 1)),
        };
        _searchShortcut = new Shortcut(SearchKey, "Search", () => RunWhenOnTop(ToggleRepoSearch));
        _statusBar = CreateStatusBar();
        ViewportChanged += (_, _) => UpdateFooterVisibility();
        _statusBar.SubViewLayout += (_, _) => LayoutVisibleShortcuts();
        _reposFrame.ViewportChanged += (_, _) => UpdateReposTitle();
        _searchPanel.Add(new Label { X = 1, Text = "/" }, _repoSearch, new Line { Y = 1, Length = Dim.Fill() });
        _reposFrame.Add(_searchPanel, _reposView);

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
        _groupsView.ValueChanged += (_, _) =>
        {
            if (!_refreshingGroups)
            {
                _markedPaths.Clear();
                RefreshRepos();
            }
        };
        _reposView.ValueChanged += (_, _) => RefreshDetails();
        _reposView.RowRender += (_, row) =>
        {
            if (row.Row >= 0 && row.Row < _visibleRepos.Count && _markedPaths.Contains(_visibleRepos[row.Row].Path))
            {
                row.RowAttribute = _reposView.HasFocus && _reposView.SelectedItem == row.Row
                    ? FocusedMarkedRow
                    : MarkedRow;
            }
        };
        _reposView.KeyDown += (_, key) =>
        {
            if (!ReferenceEquals(_app.TopRunnableView, this))
            {
                return;
            }

            if (key == Key.Space)
            {
                ToggleMark();
                key.Handled = true;
            }
            else if (key == Key.Enter && _repoSearch.Text.Length > 0)
            {
                ClearRepoSearch();
                key.Handled = true;
            }
        };
        _repoSearch.TextChanged += (_, _) =>
        {
            _searchEdited = true;
            RefreshRepos();
        };
        _repoSearch.HasFocusChanged += (_, args) =>
        {
            if (_searchPanel.Visible && !_repoSearch.HasFocus && args.NewFocused is not null)
            {
                SetSearchPanelVisible(false);
            }
        };
        _repoSearch.KeyDown += (_, key) =>
        {
            if (key == Key.Enter)
            {
                if (_searchEdited)
                {
                    FinishRepoSearch(_reposView);
                }
                else
                {
                    ClearRepoSearch();
                }

                key.Handled = true;
            }
            else if (key == Key.Tab)
            {
                SwitchPane();
                key.Handled = true;
            }
            else if (key == Key.Esc)
            {
                ClearRepoSearch();
                key.Handled = true;
            }
        };

        Add(groupsFrame, _reposFrame, detailsFrame, _statusBar);

        Reload();
        UpdateTitle();
        _reposView.SetFocus();
        _app.Keyboard.KeyDown += OnWindowShortcut;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _app.Keyboard.KeyDown -= OnWindowShortcut;
        }

        base.Dispose(disposing);
    }

    private bool IsSearchActive => _searchPanel.Visible || _repoSearch.Text.Length > 0;

    private bool IsNoGroupsSelected => _groupsView.SelectedItem == NoGroupsIndex;

    private string? SelectedGroup => _groupsView.SelectedItem is > NoGroupsIndex and var index && index < _groupItems.Count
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
        AppShortcut(Key.F5, "Sync group", () => StartSync(GetGroupReposForSync())),
        AppShortcut(Key.F6, "Sync repo", SyncSelectedRepo),
        AppShortcut(Key.Delete, "Remove", RemoveSelected),
        new(Key.Tab, "Switch pane", SwitchPane),
        _searchShortcut,
        new(Key.C.WithCtrl, "Quit", () => _app.RequestStop(this)),
    ]);

    protected override bool OnKeyDown(Key key)
    {
        if (ReferenceEquals(_app.TopRunnableView, this))
        {
            if (key == Key.Tab)
            {
                SwitchPane();
                return true;
            }

            if (key == Key.Esc)
            {
                if (IsSearchActive)
                {
                    ClearRepoSearch();
                }

                // Escape never quits the main window.
                return true;
            }
        }

        return base.OnKeyDown(key);
    }

    private void OnWindowShortcut(object? sender, Key key)
    {
        if (key.Handled || !ReferenceEquals(_app.TopRunnableView, this))
        {
            return;
        }

        // Handle these before the text editor's Copy or the group's type-ahead.
        if (key == Key.C.WithCtrl)
        {
            _app.RequestStop(this);
            key.Handled = true;
        }
        else if (key == SearchKey && !_repoSearch.HasFocus)
        {
            OpenRepoSearch();
            key.Handled = true;
        }
    }

    private void ToggleRepoSearch()
    {
        if (IsSearchActive)
        {
            ClearRepoSearch();
        }
        else
        {
            OpenRepoSearch();
        }
    }

    private void OpenRepoSearch()
    {
        _searchEdited = false;
        SetSearchPanelVisible(true);
        _repoSearch.SetFocus();
        _repoSearch.ClearAllSelection();
        _repoSearch.MoveEnd();
    }

    private void FinishRepoSearch(View target)
    {
        target.SetFocus();
        SetSearchPanelVisible(false);
    }

    private void ClearRepoSearch()
    {
        _repoSearch.Text = string.Empty;
        FinishRepoSearch(_groupsView.HasFocus ? _groupsView : _reposView);
    }

    private void SetSearchPanelVisible(bool visible)
    {
        _searchPanel.Visible = visible;
        _reposView.Y = visible ? Pos.Bottom(_searchPanel) : Pos.Absolute(0);
        var searchActive = IsSearchActive;
        _searchShortcut.Key = searchActive ? Key.Esc : SearchKey;
        _searchShortcut.Title = searchActive ? "Clear search" : "Search";
        UpdateFooterVisibility();
        UpdateReposTitle();
    }

    private void UpdateFooterVisibility()
    {
        var width = Viewport.Width;
        var compact = width is > 0 and < FullFooterWidth;
        foreach (var shortcut in _statusBar.SubViews.OfType<Shortcut>())
        {
            // Application-bound keys still work when their labels don't fit.
            if (shortcut.BindKeyToApplication)
            {
                shortcut.Visible = (!compact || (width >= 70 && shortcut.Key == Key.F2))
                    && (shortcut.Key != Key.Delete || !_searchPanel.Visible);
            }
        }
    }

    private void LayoutVisibleShortcuts()
    {
        // StatusBar's default alignment reserves space even for hidden shortcuts.
        View? previous = null;
        foreach (var shortcut in _statusBar.SubViews.Where(view => view.Visible))
        {
            shortcut.X = previous is null ? Pos.Absolute(0) : Pos.Right(previous);
            previous = shortcut;
        }
    }

    private sealed class RepoSearchField : TextField
    {
        protected override void OnTextChanged()
        {
            var insertionPoint = InsertionPoint;
            base.OnTextChanged();
            // A separately typed accent can merge into the previous grapheme.
            // In that case the caret belongs at the end, not one column before it.
            if (insertionPoint > GraphemeHelper.GetGraphemeCount(Text))
            {
                MoveEnd();
            }
        }
    }

    private void SwitchPane()
    {
        FinishRepoSearch(_groupsView.HasFocus ? _reposView : _groupsView);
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
        var showUngrouped = IsNoGroupsSelected;

        _refreshingGroups = true;
        try
        {
            _groupItems.Clear();
            _groupItems.Add(AllReposLabel);
            _groupItems.Add(NoGroupsLabel);
            foreach (var group in _list.Groups)
            {
                _groupItems.Add(group);
            }

            var index = showUngrouped ? NoGroupsIndex : selected is null ? 0 : _groupItems.IndexOf(selected);
            if (index < 0)
            {
                _markedPaths.Clear();
            }

            _groupsView.SelectedItem = Math.Max(0, index);
        }
        finally
        {
            _refreshingGroups = false;
        }

        RefreshRepos();
    }

    private void RefreshRepos()
    {
        var selectedPath = SelectedRepo?.Path;

        var query = _repoSearch.Text;
        _visibleRepos = GetReposInSelectedGroup()
            .Where(repo => repo.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        _markedPaths.IntersectWith(_visibleRepos.Select(repo => repo.Path));
        _repoNameWidth = _visibleRepos.Select(repo => repo.Name.Length).DefaultIfEmpty(4).Max();

        _repoItems.Clear();
        foreach (var repo in _visibleRepos)
        {
            _repoItems.Add(FormatRepoLine(repo));
        }

        var index = _visibleRepos.ToList().FindIndex(repo => RepoPath.Comparer.Equals(repo.Path, selectedPath));
        _reposView.SelectedItem = _visibleRepos.Count == 0 ? null : Math.Max(0, index);
        UpdateReposTitle();
        RefreshDetails();
    }

    private void ToggleMark()
    {
        if (SelectedRepo is not { } repo)
        {
            return;
        }

        if (!_markedPaths.Add(repo.Path))
        {
            _markedPaths.Remove(repo.Path);
        }

        _reposView.SetNeedsDraw();
        UpdateReposTitle();
    }

    private void UpdateReposTitle()
    {
        var query = _repoSearch.Text;
        var indicator = !_searchPanel.Visible && query.Length > 0 ? $" ‹/{query}›" : string.Empty;
        var title = $"Repos ({_markedPaths.Count} selected, Space to mark{indicator})";
        if (indicator.Length > 0 && _reposFrame.Viewport.Width is > 0 and var width && title.GetColumns() > width)
        {
            // Keep the active filter ahead of the optional marking help on narrow screens.
            title = $"Repos ({_markedPaths.Count}){indicator}";
        }

        _reposFrame.Title = title;
    }

    private string FormatRepoLine(RepoEntry repo)
    {
        var enabled = repo.Enabled ? "on " : "off";
        var state = _syncResults.TryGetValue(repo.Path, out var result)
            ? $"{SyncResultPrinter.Label(result.State),-7}  {result.Message}"
            : string.Empty;

        return $"{enabled}  {repo.Name.PadRight(_repoNameWidth)}  {state}";
    }

    private void RefreshDetails()
    {
        if (SelectedRepo is not { } repo)
        {
            _details.Text = _repoSearch.Text.Length > 0
                ? "No repos match the search."
                : _list.Repos.Count == 0
                    ? $"No repos yet. Press F2 to add one.\nList file: {_store.FilePath}"
                    : IsNoGroupsSelected ? "No repos without groups." : "No repos in this group.";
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

    private void Mutate(Func<RepoList, RepoList> change, bool clearMarksOnSuccess = false)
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

        if (clearMarksOnSuccess)
        {
            _markedPaths.Clear();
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
        if (_markedPaths.Count > 0)
        {
            var paths = _markedPaths.ToHashSet(RepoPath.Comparer);
            var batchDialog = new RepoFormDialog(_app, $"Edit {paths.Count} selected", path: null, name: null, groups: string.Empty, branch: string.Empty, batch: true);
            if (batchDialog.Run() is { } batchValues && (batchValues.Groups.Count > 0 || batchValues.Branch is not null))
            {
                Mutate(list => list.EditByPaths(paths, batchValues.Groups, batchValues.Branch), clearMarksOnSuccess: true);
            }

            return;
        }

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
        if (_markedPaths.Count > 0)
        {
            var paths = _markedPaths.ToHashSet(RepoPath.Comparer);
            Mutate(list => list.ToggleEnabledByPaths(paths));
        }
        else if (SelectedRepo is { } repo)
        {
            Mutate(list => list.SetEnabled(repo.Path, !repo.Enabled));
        }
    }

    private void RemoveSelected()
    {
        var paths = _markedPaths.ToHashSet(RepoPath.Comparer);
        var target = $"{paths.Count} selected repos";
        if (paths.Count == 0)
        {
            if (SelectedRepo is not { } repo)
            {
                return;
            }

            paths.Add(repo.Path);
            target = $"'{repo.Name}'";
        }

        var answer = MessageBox.Query(_app, "Remove repos", $"Remove {target} from the list?\nNo folders will be deleted.", "_Cancel", "_Remove");
        if (answer == 1)
        {
            Mutate(list => list.RemoveByPaths(paths));
        }
    }

    private IEnumerable<RepoEntry> GetReposInSelectedGroup()
    {
        if (IsNoGroupsSelected)
        {
            return _list.Repos.Where(repo => repo.Groups.Count == 0);
        }

        return SelectedGroup is { } group ? _list.Repos.Where(repo => repo.IsInGroup(group)) : _list.Repos;
    }

    internal IReadOnlyList<RepoEntry> GetGroupReposForSync() =>
        GetReposInSelectedGroup().Where(repo => repo.Enabled).ToList();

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
