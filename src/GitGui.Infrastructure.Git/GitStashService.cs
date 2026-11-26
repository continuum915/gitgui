using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitStashService : IGitStashService
{
    private readonly IGitProcessRunner _processRunner;

    public GitStashService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<IReadOnlyList<GitStash>> ListAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        // No refs/stash (never stashed, or all dropped): an empty list, not an error.
        var exists = await RunAsync(repositoryPath, executable, ["rev-parse", "--verify", "--quiet", "refs/stash"], cancellationToken);
        if (exists.ExitCode != 0)
        {
            return [];
        }

        var result = await RunAsync(
            repositoryPath,
            executable,
            ["-c", "core.quotepath=off", "-c", "color.ui=never", "stash", "list", "-z", $"--format={StashParser.Format}"],
            cancellationToken);
        result.EnsureSuccess("Unable to read the stashes.");
        return StashParser.ParseList(result.StandardOutput);
    }

    private Task<GitCommandResult> RunAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken) =>
        _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, arguments, cancellationToken);
}
