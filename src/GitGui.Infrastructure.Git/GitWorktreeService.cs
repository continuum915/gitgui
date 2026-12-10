using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitWorktreeService : IGitWorktreeService
{
    private readonly IGitProcessRunner _processRunner;

    public GitWorktreeService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<IReadOnlyList<GitWorktree>> ListAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(repositoryPath, executable, ["worktree", "list", "--porcelain"], cancellationToken);
        result.EnsureSuccess("Unable to list the worktrees.");
        return WorktreeParser.Parse(result.StandardOutput, Directory.Exists);
    }

    public async Task AddAsync(string repositoryPath, GitWorktreeAdd add, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        RequireNotOption(add.Branch);
        if (add.StartPoint is { } start)
        {
            RequireNotOption(start);
        }

        var folder = CreateFolder.Prepare(add.Path);
        IReadOnlyList<string> arguments = add.Mode switch
        {
            // Never --force: a branch another worktree has checked out makes Git refuse.
            WorktreeBranchMode.Existing => ["worktree", "add", "--", folder.Path, add.Branch],
            WorktreeBranchMode.New => ["worktree", "add", "-b", add.Branch, "--", folder.Path, add.StartPoint ?? "HEAD"],
            _ => ["worktree", "add", "--track", "-b", add.Branch, "--", folder.Path, $"refs/remotes/{add.StartPoint}"]
        };

        try
        {
            var result = await RunAsync(repositoryPath, executable, arguments, cancellationToken);
            if (result.ExitCode != 0)
            {
                // Git checks the branch and the folder before writing anything, so a refusal changed nothing.
                throw new GitCommandException(
                    result.StandardError.Contains("already used by worktree", StringComparison.OrdinalIgnoreCase) || result.StandardError.Contains("already checked out", StringComparison.OrdinalIgnoreCase)
                        ? $"{add.Branch} is already checked out in another worktree."
                        : $"Git could not add a worktree at {folder.Path}.",
                    result,
                    isRefusal: true);
            }
        }
        catch (Exception exception)
        {
            await folder.CleanUpAsync(exception is OperationCanceledException ? "Cancelled." : exception.Message);
            throw;
        }
    }

    public async Task RemoveAsync(string repositoryPath, string worktreePath, WorktreeRemoveForce force, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "worktree", "remove" };
        arguments.AddRange(force switch
        {
            WorktreeRemoveForce.Changes => ["--force"],
            WorktreeRemoveForce.Locked => ["--force", "--force"],
            _ => []
        });
        arguments.AddRange(["--", worktreePath]);

        var result = await RunAsync(repositoryPath, executable, arguments, cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new GitCommandException(RemoveRefusal(worktreePath, result), result, isRefusal: true);
        }
    }

    public async Task PruneAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(repositoryPath, executable, ["worktree", "prune"], cancellationToken);
        result.EnsureSuccess("Git could not clean up the missing worktrees.");
    }

    public async Task<GitChangeCount> ChangeCountAsync(string worktreePath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(worktreePath, executable, ["status", "--porcelain=v1", "--untracked-files=normal"], cancellationToken);
        result.EnsureSuccess($"Unable to read the status of {worktreePath}.");
        var lines = result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var untracked = lines.Count(line => line.StartsWith("??", StringComparison.Ordinal));
        return new GitChangeCount(lines.Length - untracked, untracked);
    }

    public Task<GitBaseDistances?> BaseDistancesAsync(string repositoryPath, string? mainBranch, IReadOnlyList<string> branches, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        new BaseDistanceReader(_processRunner).ReadAsync(repositoryPath, mainBranch, branches, executable, cancellationToken);

    // Git's own words for the two common refusals; anything else keeps Git's text in the details.
    private static string RemoveRefusal(string path, GitCommandResult result) =>
        result.StandardError.Contains("modified or untracked files", StringComparison.OrdinalIgnoreCase)
            ? $"{path} has uncommitted or untracked files, so it was not removed."
            : result.StandardError.Contains("locked working tree", StringComparison.OrdinalIgnoreCase)
                ? $"{path} is locked, so it was not removed."
                : $"Git did not remove the worktree at {path}.";

    private static void RequireNotOption(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.StartsWith('-'))
        {
            throw new ArgumentException("That is not a branch name.", nameof(value));
        }
    }

    private Task<GitCommandResult> RunAsync(string workingDirectory, GitExecutableInfo executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        _processRunner.RunAsync(executable.ExecutablePath, workingDirectory, arguments, cancellationToken);
}
