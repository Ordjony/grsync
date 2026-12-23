using System.ComponentModel;
using System.Diagnostics;

namespace GitRepoSync.Core.Git;

/// <summary>
/// Runs the git executable in a working directory and captures its output.
/// </summary>
public sealed class GitRunner(string executable = "git")
{
    /// <exception cref="TimeoutException">Git did not finish within <paramref name="timeout"/>.</exception>
    /// <exception cref="GitNotFoundException">The git executable could not be started.</exception>
    public async Task<GitResult> RunAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        using var process = new Process { StartInfo = CreateStartInfo(workingDirectory, arguments) };

        try
        {
            process.Start();
        }
        catch (Win32Exception exception)
        {
            throw new GitNotFoundException(executable, exception);
        }

        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var error = process.StandardError.ReadToEndAsync(CancellationToken.None);

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        try
        {
            await process.WaitForExitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException)
        {
            KillQuietly(process);
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"git {string.Join(' ', arguments)} did not finish within {timeout.TotalSeconds:0} s.");
        }

        return new GitResult(process.ExitCode, (await output).Trim(), (await error).Trim());
    }

    private static void KillQuietly(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
    }

    private ProcessStartInfo CreateStartInfo(string workingDirectory, IReadOnlyList<string> arguments)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        // A sync runs unattended, often several repos at once: a credential prompt would hang it until the timeout.
        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GCM_INTERACTIVE"] = "never";

        // Git localizes its "fatal:" and "error:" prefixes; GitResult.ErrorSummary looks for the English ones.
        startInfo.Environment["LC_ALL"] = "C";

        return startInfo;
    }
}
