namespace GitRepoSync.Core.Git;

/// <summary>
/// Exit code and trimmed output of one git invocation.
/// </summary>
public sealed record GitResult(int ExitCode, string Output, string Error)
{
    public bool Succeeded => ExitCode == 0;

    /// <summary>
    /// The most useful line of git's error output for a one-line report.
    /// </summary>
    public string ErrorSummary
    {
        get
        {
            var lines = Error.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return lines.FirstOrDefault(line => line.StartsWith("fatal:", StringComparison.Ordinal) || line.StartsWith("error:", StringComparison.Ordinal))
                ?? lines.LastOrDefault()
                ?? $"git exited with code {ExitCode}";
        }
    }
}
