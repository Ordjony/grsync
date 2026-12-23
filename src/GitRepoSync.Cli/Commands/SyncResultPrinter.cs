using GitRepoSync.Core.Sync;

namespace GitRepoSync.Cli.Commands;

/// <summary>
/// Writes one line per finished repo as results arrive from parallel syncs.
/// </summary>
internal sealed class SyncResultPrinter(TextWriter output, bool useColor, int nameWidth)
{
    private readonly Lock _gate = new();

    public static string Label(SyncState state) => state switch
    {
        SyncState.Running => "syncing",
        SyncState.Updated => "updated",
        SyncState.Fetched => "fetched",
        SyncState.UpToDate => "current",
        SyncState.Skipped => "skipped",
        SyncState.Failed => "failed",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };

    public static string Summary(IReadOnlyCollection<SyncResult> results)
    {
        int Count(SyncState state) => results.Count(result => result.State == state);

        return $"{Count(SyncState.Updated)} updated, {Count(SyncState.Fetched)} fetched, {Count(SyncState.UpToDate)} current, "
            + $"{Count(SyncState.Skipped)} skipped, {Count(SyncState.Failed)} failed";
    }

    public void Print(SyncResult result)
    {
        if (!result.IsFinished)
        {
            return;
        }

        var line = $"{Colorize(Label(result.State).PadRight(7), result.State)}  {result.Repo.Name.PadRight(nameWidth)}  {result.Message}";
        lock (_gate)
        {
            output.WriteLine(line);
        }
    }

    private string Colorize(string text, SyncState state)
    {
        var color = state switch
        {
            SyncState.Updated => "32",
            SyncState.Fetched => "36",
            SyncState.Skipped => "33",
            SyncState.Failed => "31",
            _ => null,
        };

        return useColor && color is not null ? $"\e[{color}m{text}\e[0m" : text;
    }
}
