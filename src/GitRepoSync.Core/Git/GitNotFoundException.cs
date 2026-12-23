namespace GitRepoSync.Core.Git;

/// <summary>
/// The git executable is missing or cannot be started.
/// </summary>
public sealed class GitNotFoundException(string executable, Exception innerException)
    : Exception($"Could not start '{executable}'. Is git installed and on PATH?", innerException);
