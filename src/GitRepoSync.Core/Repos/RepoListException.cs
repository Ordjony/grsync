namespace GitRepoSync.Core.Repos;

/// <summary>
/// A user-facing error about the repo list: a bad reference, a duplicate entry or an unreadable file.
/// </summary>
public sealed class RepoListException(string message, Exception? innerException = null)
    : Exception(message, innerException);
