using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitBranchService : IGitBranchService
{
    private const string RemotesPrefix = "refs/remotes/";

    private static readonly string[] Quiet = ["-c", "core.quotepath=off", "-c", "color.ui=never"];

    private readonly IGitProcessRunner _processRunner;

    public GitBranchService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<IReadOnlyList<GitBranch>> ListAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var result = await ForEachRefAsync(repositoryPath, executable, withWorktreePath: true, cancellationToken);

        // The worktreepath field is newer than the rest; an old Git that rejects it still gets a list, without worktree paths.
        if (result.ExitCode != 0)
        {
            result = await ForEachRefAsync(repositoryPath, executable, withWorktreePath: false, cancellationToken);
        }

        result.EnsureSuccess("Unable to list the branches.");

        // Says where each remote branch's remote ends ("team/upstream/main"); without it the first segment is used.
        var remotes = await _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, ["remote"], cancellationToken);
        string[] names = remotes.ExitCode == 0 ? remotes.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        return BranchParser.Parse(result.StandardOutput, repositoryPath, names);
    }

    public async Task<bool> IsValidNameAsync(
        string repositoryPath,
        string name,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        // check-ref-format would treat a leading '-' as an option and expands forms like @{-1}; neither is a new name.
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith('-'))
        {
            return false;
        }

        var result = await _processRunner.RunAsync(
            executable.ExecutablePath, repositoryPath, ["check-ref-format", "--branch", name], cancellationToken);
        return result.ExitCode == 0 && result.StandardOutput.Trim() == name;
    }

    public async Task<IReadOnlyList<string>> DifferingPathsAsync(
        string repositoryPath,
        string target,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(target) || target.StartsWith('-'))
        {
            throw new ArgumentException("That is not a ref or commit.", nameof(target));
        }

        // A failure (an unborn HEAD, a target that vanished) means no path is known to block: the switch then decides.
        var result = await _processRunner.RunAsync(
            executable.ExecutablePath, repositoryPath, [.. Quiet, "diff", "--name-only", "--no-renames", "-z", "HEAD", target, "--"], cancellationToken);
        return result.ExitCode == 0 ? result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
    }

    public async Task<GitBranchLoss> OnlyHereAsync(
        string repositoryPath,
        string name,
        string tipId,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith('-') || string.IsNullOrWhiteSpace(tipId) || !tipId.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("That is not a branch and its tip.", nameof(name));
        }

        string[] range = [tipId, "--not", .. Others(name), "--tags", "HEAD"];
        var count = await _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, ["rev-list", "--count", .. range], cancellationToken);
        count.EnsureSuccess("Unable to read which commits only this branch has.");
        var total = int.Parse(count.StandardOutput.Trim(), System.Globalization.CultureInfo.InvariantCulture);
        if (total == 0)
        {
            return GitBranchLoss.None;
        }

        var log = await _processRunner.RunAsync(
            executable.ExecutablePath,
            repositoryPath,
            [.. Quiet, "log", "-z", $"--max-count={GitBranchLoss.SampleSize}", $"--format={OverwrittenLog.Format}", .. range],
            cancellationToken);
        log.EnsureSuccess("Unable to list the commits only this branch has.");
        return new GitBranchLoss(total, OverwrittenLog.Parse(log.StandardOutput));
    }

    // Every branch but this one. --exclude takes the name relative to the next --branches or --remotes (a full ref excludes
    // nothing) and applies to that one option only. A remote-tracking branch also leaves out the remotes' HEADs, one of
    // which may point at it (the others point at branches --remotes lists anyway).
    private static string[] Others(string name) => name.StartsWith(RemotesPrefix, StringComparison.Ordinal)
        ? ["--branches", $"--exclude={name[RemotesPrefix.Length..]}", "--exclude=*/HEAD", "--remotes"]
        : [$"--exclude={name}", "--branches", "--remotes"];

    private Task<GitCommandResult> ForEachRefAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        bool withWorktreePath,
        CancellationToken cancellationToken) =>
        _processRunner.RunAsync(
            executable.ExecutablePath,
            repositoryPath,
            [.. Quiet, "for-each-ref", $"--format={BranchParser.Format(withWorktreePath)}", "refs/heads", "refs/remotes"],
            cancellationToken);
}
