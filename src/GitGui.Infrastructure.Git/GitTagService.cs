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
}
