using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitCommitService : IGitCommitService
{
    private readonly IGitProcessRunner _processRunner;

    public GitCommitService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<string?> ReadAuthorIdentityAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var result = await _processRunner.RunAsync(
            executable.ExecutablePath,
            repositoryPath,
            ["var", "GIT_AUTHOR_IDENT"],
            cancellationToken);

        return result.ExitCode == 0 ? result.StandardOutput.Trim() : null;
    }

    public Task<GitCommitResult> CommitAsync(
        string repositoryPath,
        string summary,
        string body,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default) =>
        RunCommitAsync(repositoryPath, ["commit"], summary, body, executable, cancellationToken);

    public Task<GitCommitResult> AmendAsync(
        string repositoryPath,
        string summary,
        string body,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default) =>
        RunCommitAsync(repositoryPath, ["commit", "--amend"], summary, body, executable, cancellationToken);

    public async Task<GitLastCommit?> ReadLastCommitAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        // An unborn branch has no HEAD commit: rev-parse fails and there is nothing to amend.
        var head = await _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, ["rev-parse", "--verify", "--quiet", "HEAD"], cancellationToken);
        if (head.ExitCode != 0)
        {
            return null;
        }

        var log = await _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, ["log", "-1", "--format=%H%x00%cI%x00%B", "HEAD"], cancellationToken);
        log.EnsureSuccess("Unable to read the last commit.");
        var parts = log.StandardOutput.Split('\0', 3);
        var (summary, body) = GitLastCommit.SplitMessage(parts[2]);
        return new GitLastCommit(parts[0].Trim(), summary, body, DateTimeOffset.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
    }

    public async Task<IReadOnlyList<string>> ReadRemoteBranchesWithHeadAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var result = await _processRunner.RunAsync(
            executable.ExecutablePath,
            repositoryPath,
            ["for-each-ref", "--contains", "HEAD", "--format=%(refname)", "refs/remotes"],
            cancellationToken);
        result.EnsureSuccess("Unable to read which remote branches have the last commit.");

        // origin/HEAD only points at another remote branch; it is left out.
        return result.StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(name => name["refs/remotes/".Length..])
            .Where(name => !name.EndsWith("/HEAD", StringComparison.Ordinal))
            .ToArray();
    }

    private async Task<GitCommitResult> RunCommitAsync(
        string repositoryPath,
        IReadOnlyList<string> command,
        string summary,
        string body,
        GitExecutableInfo executable,
        CancellationToken cancellationToken)
    {
        // No -a and no --no-verify: only the index is committed and hooks/signing run as configured.
        var arguments = new List<string>(command) { "-m", summary };
        if (!string.IsNullOrWhiteSpace(body))
        {
            arguments.AddRange(["-m", body]);
        }

        var commit = await _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, arguments, cancellationToken);
        commit.EnsureSuccess("Git did not create the commit.");

        var head = await _processRunner.RunAsync(
            executable.ExecutablePath,
            repositoryPath,
            ["rev-parse", "--short", "HEAD"],
            cancellationToken);

        head.EnsureSuccess("The commit was created, but its ID could not be read.");
        return new GitCommitResult(head.StandardOutput.Trim(), summary);
    }
}
