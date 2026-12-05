using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitTagService : IGitTagService
{
    private readonly IGitProcessRunner _processRunner;

    public GitTagService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<IReadOnlyList<GitTag>> ListAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var result = await _processRunner.RunAsync(
            executable.ExecutablePath,
            repositoryPath,
            ["-c", "core.quotepath=off", "for-each-ref", "--sort=-creatordate", $"--format={TagParser.Format}", "refs/tags"],
            cancellationToken);
        result.EnsureSuccess("Unable to read the tags.");
        return TagParser.Parse(result.StandardOutput);
    }

    public async Task<bool> IsValidNameAsync(string repositoryPath, string name, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        // A leading '-' would read as an option; check-ref-format checks the rest.
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith('-'))
        {
            return false;
        }

        var result = await _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, ["check-ref-format", $"refs/tags/{name}"], cancellationToken);
        return result.ExitCode == 0;
    }

    public async Task CreateAsync(string repositoryPath, string name, string? message, string commitId, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> arguments = message is null
            ? ["tag", name, commitId]
            : ["tag", "-a", name, "-m", message, commitId];
        var result = await _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, arguments, cancellationToken);
        result.EnsureSuccess($"Unable to create the tag {name}.");
    }

    public async Task<IReadOnlyList<string>> ListRemotesAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var result = await _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, ["remote"], cancellationToken);
        result.EnsureSuccess("Unable to list the remotes.");
        return result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public Task PushAsync(string repositoryPath, string remote, string? name, IProgress<GitProgress>? progress, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        if (remote.StartsWith('-') || name?.StartsWith('-') == true)
        {
            throw new ArgumentException("That is not a remote and a tag.", nameof(name));
        }

        // --end-of-options keeps the remote and the ref from ever being read as options. No --no-verify: the server's hooks decide.
        IReadOnlyList<string> arguments = name is null
            ? ["push", "--progress", "--tags", "--end-of-options", remote]
            : ["push", "--progress", "--end-of-options", remote, $"refs/tags/{name}"];
        return RemoteStreaming.RunAsync(
            _processRunner,
            new RemoteRun(name is null ? "Push tags" : "Push tag", repositoryPath, executable, remote, progress),
            arguments,
            cancellationToken);
    }
}
