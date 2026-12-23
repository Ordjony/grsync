using System.Text.Json.Serialization;

namespace GitRepoSync.Core.Repos;

/// <summary>
/// A local git repository that grsync keeps in sync.
/// </summary>
public sealed record RepoEntry
{
    public required string Name { get; init; }

    public required string Path { get; init; }

    public IReadOnlyList<string> Groups
    {
        get;
        init => field = value ?? [];
    } = [];

    public bool Enabled { get; init; } = true;

    /// <summary>
    /// The only branch sync pulls into; on any other branch the repo is just fetched, unless sync is told to switch.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Branch { get; init; }

    public bool IsInGroup(string group) => Groups.Contains(group, StringComparer.OrdinalIgnoreCase);
}
