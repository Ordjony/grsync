namespace GitRepoSync.Core.Repos;

/// <summary>
/// Normalizes and compares repository folder paths the way the host file system does.
/// </summary>
public static class RepoPath
{
    public static StringComparer Comparer { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static string Normalize(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var fullPath = Path.GetFullPath(ExpandHome(path.Trim()));
        var root = Path.GetPathRoot(fullPath);

        return fullPath == root ? fullPath : Path.TrimEndingDirectorySeparator(fullPath);
    }

    public static bool AreSame(string left, string right) => Comparer.Equals(Normalize(left), Normalize(right));

    private static string ExpandHome(string path)
    {
        var startsWithHome = path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith(@"~\", StringComparison.Ordinal);
        if (!startsWithHome)
        {
            return path;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return path.Length == 1 ? home : Path.Join(home, path[2..]);
    }
}
