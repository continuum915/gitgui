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
        return _statusParser.Parse(result.StandardOutput) with
        {
            InProgressOperation = operation.Kind,
            Operation = operation.Kind == GitOperationKind.None ? null : operation
        };
    }
}
