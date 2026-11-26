using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitRepositoryLocator : IGitRepositoryLocator
{
    private readonly IGitProcessRunner _processRunner;

    public GitRepositoryLocator(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public bool CandidateDirectoryExists(string candidatePath) => Directory.Exists(candidatePath);

    public async Task<string> ResolveRepositoryRootAsync(
        string candidatePath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(candidatePath))
        {
            throw new ArgumentException("Repository path is required.", nameof(candidatePath));
        }

        if (!Directory.Exists(candidatePath))
        {
            throw new DirectoryNotFoundException($"Directory does not exist: {candidatePath}");
        }

        var result = await _processRunner.RunAsync(
            executable.ExecutablePath,
            candidatePath,
            ["rev-parse", "--show-toplevel"],
            cancellationToken);

        result.EnsureSuccess($"'{candidatePath}' is not inside a Git repository.");

        var root = result.StandardOutput.Trim();
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new InvalidOperationException("Git returned an empty repository root.");
        }

        // Git prints forward slashes on Windows; normalize so identity and recents compare consistently.
        return Path.GetFullPath(root);
    }
}
