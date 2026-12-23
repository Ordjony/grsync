using System.Text.Json;

namespace GitRepoSync.Core.Repos;

/// <summary>
/// Reads and writes the repo list file.
/// </summary>
public sealed class RepoListStore(string filePath)
{
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LockRetryDelay = TimeSpan.FromMilliseconds(50);

    public string FilePath { get; } = Path.GetFullPath(filePath);

    public async Task<RepoList> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(FilePath))
        {
            return new RepoList();
        }

        try
        {
            await using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return await JsonSerializer.DeserializeAsync(stream, RepoListJsonContext.Default.RepoList, cancellationToken)
                ?? new RepoList();
        }
        catch (JsonException exception)
        {
            throw new RepoListException($"'{FilePath}' is not a valid repo list: {exception.Message}", exception);
        }
    }

    /// <summary>
    /// Reloads the list from disk, applies the change and saves the result.
    /// </summary>
    public async Task<RepoList> UpdateAsync(Func<RepoList, RepoList> change, CancellationToken cancellationToken = default)
    {
        await using var fileLock = await AcquireLockAsync(cancellationToken);

        var updated = change(await LoadAsync(cancellationToken));
        await SaveAsync(updated, cancellationToken);
        return updated;
    }

    private async Task SaveAsync(RepoList list, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

        var temporaryPath = FilePath + ".tmp";
        await using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(stream, list, RepoListJsonContext.Default.RepoList, cancellationToken);
            await stream.FlushAsync(cancellationToken);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporaryPath, FilePath, overwrite: true);
    }

    private async Task<FileStream> AcquireLockAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

        var lockPath = FilePath + ".lock";
        var deadline = DateTime.UtcNow + LockTimeout;

        while (true)
        {
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(LockRetryDelay, cancellationToken);
            }
            catch (IOException exception)
            {
                throw new RepoListException($"Another grsync process is holding '{lockPath}'. Try again when it finishes.", exception);
            }
        }
    }
}
