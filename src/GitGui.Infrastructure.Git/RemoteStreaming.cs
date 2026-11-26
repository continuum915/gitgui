using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>One remote command run: what the failure toast calls it ("Fetch"), where, and who hears its progress.</summary>
/// <param name="RemoteName">The remote's name for server phases ("origin: Counting objects 40%"), or null when not known.</param>
internal sealed record RemoteRun(
    string Operation,
    string RepositoryPath,
    GitExecutableInfo Executable,
    string? RemoteName,
    IProgress<GitProgress>? Progress);

/// <summary>
/// The streaming half of <see cref="GitRemoteService"/>: runs a remote command through
/// <see cref="IGitProcessRunner.RunStreamingAsync"/>, reports each progress line Git prints and turns a failure into
/// <see cref="RemoteFailure"/>. The caller passes <c>--progress</c> (Git prints nothing when stderr is not a terminal).
/// </summary>
internal static class RemoteStreaming
{
    public static async Task RunAsync(
        IGitProcessRunner runner,
        RemoteRun run,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var result = await runner.RunStreamingAsync(
            run.Executable.ExecutablePath, run.RepositoryPath, arguments, line => Report(line, run), cancellationToken);
        if (result.ExitCode != 0)
        {
            throw RemoteFailure.For(run.Operation, result);
        }
    }

    /// <summary>
    /// <c>git fetch --progress</c>. A fetch stopped while receiving leaves <c>objects/pack/tmp_pack_*</c> as large as what had
    /// arrived; the ones this run created are removed once Git has exited (the runner returns only then).
    /// </summary>
    public static async Task FetchAsync(IGitProcessRunner runner, RemoteRun run, CancellationToken cancellationToken)
    {
        var packs = await TempPacks.ListAsync(runner, run.RepositoryPath, run.Executable, cancellationToken);
        try
        {
            await RunAsync(runner, run, ["fetch", "--progress"], cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await packs.RemoveNewAsync();
            throw;
        }
    }

    private static void Report(string line, RemoteRun run)
    {
        if (run.Progress is not null && GitProgressParser.Parse(line, run.RemoteName) is { } report)
        {
            run.Progress.Report(report);
        }
    }
}
