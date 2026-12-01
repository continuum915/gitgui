using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitRepositoryStatusService : IGitRepositoryStatusService
{
    private readonly IGitProcessRunner _processRunner;
    private readonly IGitStatusParser _statusParser;
    private readonly GitOperationDetector _operationDetector;

    public GitRepositoryStatusService(IGitProcessRunner processRunner, IGitStatusParser statusParser)
    {
        _processRunner = processRunner;
        _statusParser = statusParser;
        _operationDetector = new GitOperationDetector(processRunner);
    }

    public async Task<GitRepositoryStatus> GetStatusAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(repositoryPath))
        {
            throw new DirectoryNotFoundException($"Repository path does not exist: {repositoryPath}");
        }

        var result = await _processRunner.RunAsync(
            executable.ExecutablePath,
            repositoryPath,
            ["status", "--porcelain=v2", "--branch", "--untracked-files=all", "-z"],
            cancellationToken);

        result.EnsureSuccess("Unable to read repository status.");

        var operation = await _operationDetector.DescribeAsync(repositoryPath, executable, cancellationToken);
        var status = _statusParser.Parse(result.StandardOutput);
        var conflicted = status.Files.Any(file => file.IsUnmerged);
        return status with
        {
            InProgressOperation = operation.Kind,
            Operation = operation.Kind == GitOperationKind.None ? null : operation,
            Uncommitted = conflicted && operation.Kind == GitOperationKind.None
                ? await ReadUncommittedAsync(repositoryPath, executable, cancellationToken)
                : null
        };
    }

    // Conflicts with nothing in progress: name the newest stash (Git keeps a stash whose restore conflicted) and how many
    // commits HEAD gained since it was made. Every read is best effort; a failure just leaves the detail out.
    private async Task<GitUncommittedConflict> ReadUncommittedAsync(string root, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var listed = await _processRunner.RunAsync(executable.ExecutablePath, root,
            ["-c", "color.ui=never", "stash", "list", "-1", "-z", $"--format={StashParser.Format}"], cancellationToken);
        var stash = listed.ExitCode == 0 ? StashParser.ParseList(listed.StandardOutput).FirstOrDefault() : null;
        if (stash is null)
        {
            return GitUncommittedConflict.WithoutStash;
        }

        var newCommits = 0;
        if (stash.ParentIds.Count > 0)
        {
            var counted = await _processRunner.RunAsync(executable.ExecutablePath, root,
                ["rev-list", "--count", $"{stash.ParentIds[0]}..HEAD", "--"], cancellationToken);
            _ = counted.ExitCode == 0 && int.TryParse(counted.StandardOutput.Trim(), out newCommits);
        }

        return new GitUncommittedConflict(stash.Id, stash.Subject, stash.Message, GitUncommittedConflict.LooksLikeAutostash(stash.Subject), newCommits);
    }
}
