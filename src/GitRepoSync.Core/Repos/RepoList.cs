using System.Text.Json.Serialization;

namespace GitRepoSync.Core.Repos;

/// <summary>
/// The full set of repositories grsync knows about; every change returns a new list.
/// </summary>
public sealed record RepoList
{
    public IReadOnlyList<RepoEntry> Repos { get; init; } = [];

    [JsonIgnore]
    public IReadOnlyList<string> Groups =>
        Repos.SelectMany(repo => repo.Groups)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public RepoList Add(string path, string? name = null, IEnumerable<string>? groups = null, string? branch = null)
    {
        var fullPath = RepoPath.Normalize(path);
        var repoName = string.IsNullOrWhiteSpace(name) ? Path.GetFileName(fullPath) : name.Trim();

        if (string.IsNullOrEmpty(repoName))
        {
            throw new RepoListException($"Cannot derive a name from '{fullPath}'. Pass one with --name.");
        }

        var samePath = Repos.FirstOrDefault(repo => RepoPath.Comparer.Equals(repo.Path, fullPath));
        if (samePath is not null)
        {
            throw new RepoListException($"'{fullPath}' is already in the list as '{samePath.Name}'.");
        }

        if (FindByName(repoName) is not null)
        {
            throw new RepoListException($"The name '{repoName}' is already used. Pass a different one with --name.");
        }

        var entry = new RepoEntry
        {
            Name = repoName,
            Path = fullPath,
            Groups = MergeGroups([], groups ?? []),
            Branch = ValidateBranchName(branch),
        };

        return this with { Repos = [.. Repos, entry] };
    }

    public RepoList Remove(string reference)
    {
        var repo = Find(reference);
        return this with { Repos = Repos.Where(entry => entry != repo).ToList() };
    }

    public RepoList RemoveByPaths(IReadOnlySet<string> paths) =>
        this with { Repos = Repos.Where(repo => !paths.Contains(repo.Path)).ToList() };

    /// <summary>
    /// Adds groups to the repositories with the given stored paths, leaving branches unchanged when blank.
    /// </summary>
    public RepoList EditByPaths(IReadOnlySet<string> paths, IEnumerable<string> groups, string? branch)
    {
        var added = MergeGroups([], groups);
        var newBranch = ValidateBranchName(branch);
        return UpdateByPaths(paths, repo => repo with
        {
            Groups = added.Count == 0 ? repo.Groups : MergeGroups(repo.Groups, added),
            Branch = newBranch ?? repo.Branch,
        });
    }

    /// <summary>
    /// Disables the entire selection if any selected repo is enabled; otherwise enables it.
    /// </summary>
    public RepoList ToggleEnabledByPaths(IReadOnlySet<string> paths)
    {
        var enable = !Repos.Any(repo => paths.Contains(repo.Path) && repo.Enabled);
        return UpdateByPaths(paths, repo => repo with { Enabled = enable });
    }

    public RepoList AddToGroups(string reference, IEnumerable<string> groups) =>
        Replace(Find(reference), repo => repo with { Groups = MergeGroups(repo.Groups, groups) });

    public RepoList RemoveFromGroup(string reference, string group)
    {
        var repo = Find(reference);
        if (!repo.IsInGroup(group))
        {
            throw new RepoListException($"'{repo.Name}' is not in group '{group}'.");
        }

        return Replace(repo, entry => entry with
        {
            Groups = entry.Groups.Where(existing => !string.Equals(existing, group, StringComparison.OrdinalIgnoreCase)).ToList(),
        });
    }

    public RepoList SetGroups(string reference, IEnumerable<string> groups) =>
        Replace(Find(reference), repo => repo with { Groups = MergeGroups([], groups) });

    public RepoList SetEnabled(string reference, bool enabled) =>
        Replace(Find(reference), repo => repo with { Enabled = enabled });

    /// <summary>
    /// Sets the branch sync pulls into, or clears it when <paramref name="branch"/> is null or blank.
    /// </summary>
    public RepoList SetBranch(string reference, string? branch) =>
        Replace(Find(reference), repo => repo with { Branch = ValidateBranchName(branch) });

    /// <summary>
    /// Finds a repo by name, or by path when no name matches.
    /// </summary>
    public RepoEntry Find(string reference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);

        var repo = FindByName(reference.Trim()) ?? FindByPath(reference);
        return repo ?? throw new RepoListException($"No repo named or located at '{reference}'.");
    }

    /// <summary>
    /// Picks the enabled repos to sync: those in the group, or all of them when no group is given.
    /// </summary>
    public IReadOnlyList<RepoEntry> SelectForSync(string? group)
    {
        if (group is not null && !Groups.Contains(group, StringComparer.OrdinalIgnoreCase))
        {
            throw new RepoListException($"There is no group '{group}'.");
        }

        return Repos
            .Where(repo => repo.Enabled && (group is null || repo.IsInGroup(group)))
            .ToList();
    }

    private RepoEntry? FindByName(string name) =>
        Repos.FirstOrDefault(repo => string.Equals(repo.Name, name, StringComparison.OrdinalIgnoreCase));

    private RepoEntry? FindByPath(string path)
    {
        string fullPath;
        try
        {
            fullPath = RepoPath.Normalize(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        return Repos.FirstOrDefault(repo => RepoPath.Comparer.Equals(repo.Path, fullPath));
    }

    private RepoList Replace(RepoEntry repo, Func<RepoEntry, RepoEntry> change) =>
        this with { Repos = Repos.Select(entry => entry == repo ? change(entry) : entry).ToList() };

    private RepoList UpdateByPaths(IReadOnlySet<string> paths, Func<RepoEntry, RepoEntry> change) =>
        this with { Repos = Repos.Select(repo => paths.Contains(repo.Path) ? change(repo) : repo).ToList() };

    private static List<string> MergeGroups(IEnumerable<string> existing, IEnumerable<string> added)
    {
        var merged = existing.ToList();
        foreach (var group in added.Select(ValidateGroupName))
        {
            if (!merged.Contains(group, StringComparer.OrdinalIgnoreCase))
            {
                merged.Add(group);
            }
        }

        return merged;
    }

    private static string ValidateGroupName(string group)
    {
        var trimmed = group.Trim();
        if (trimmed.Length == 0 || trimmed.Any(char.IsWhiteSpace) || trimmed.Contains(','))
        {
            throw new RepoListException($"'{group}' is not a valid group name: use a single word without spaces or commas.");
        }

        return trimmed;
    }

    private static string? ValidateBranchName(string? branch)
    {
        if (string.IsNullOrWhiteSpace(branch))
        {
            return null;
        }

        var trimmed = branch.Trim();
        if (trimmed.Any(char.IsWhiteSpace))
        {
            throw new RepoListException($"'{branch}' is not a valid branch name: it contains whitespace.");
        }

        return trimmed;
    }
}
