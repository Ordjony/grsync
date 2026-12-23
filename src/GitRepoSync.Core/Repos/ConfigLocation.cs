namespace GitRepoSync.Core.Repos;

/// <summary>
/// Decides which repo list file grsync uses.
/// </summary>
public static class ConfigLocation
{
    public const string EnvironmentVariable = "GRS_CONFIG";

    private const string AppFolderName = "grsync";
    private const string FileName = "repos.json";

    /// <summary>
    /// Returns the explicit path if given, else the <c>GRS_CONFIG</c> variable, else the per-user config folder.
    /// </summary>
    public static string Resolve(string? explicitPath, Func<string, string?>? getEnvironmentVariable = null)
    {
        getEnvironmentVariable ??= Environment.GetEnvironmentVariable;

        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return RepoPath.Normalize(explicitPath);
        }

        var fromEnvironment = getEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            return RepoPath.Normalize(fromEnvironment);
        }

        return Path.Join(UserConfigDirectory(getEnvironmentVariable), AppFolderName, FileName);
    }

    private static string UserConfigDirectory(Func<string, string?> getEnvironmentVariable)
    {
        if (OperatingSystem.IsWindows())
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        }

        var xdgConfigHome = getEnvironmentVariable("XDG_CONFIG_HOME");
        return Path.IsPathFullyQualified(xdgConfigHome ?? string.Empty)
            ? xdgConfigHome!
            : Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
    }
}
