using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

public sealed class GitBranchChangeService : IGitBranchChangeService
{
    private readonly IGitProcessRunner _processRunner;

    public GitBranchChangeService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task SwitchAsync(
        string repositoryPath,
        string branchName,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        RequireNotOption(branchName);

        // --no-guess: never turn an unknown name into a new tracking branch. No --force, no --discard-changes, no --merge.
        var result = await RunAsync(repositoryPath, executable, ["switch", "--no-guess", branchName], cancellationToken);
        result.EnsureSuccess($"Git refused to switch to '{branchName}', so nothing was changed. If you have local changes that conflict with it, commit or discard them first.");
    }

    public async Task CreateAsync(
        string repositoryPath,
        string branchName,
        bool switchToIt,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        RequireNotOption(branchName);

        // switch -c / branch (never -C / -f): an existing branch makes Git refuse instead of being reset.
        IReadOnlyList<string> arguments = switchToIt ? ["switch", "-c", branchName] : ["branch", branchName];
        var result = await RunAsync(repositoryPath, executable, arguments, cancellationToken);
        result.EnsureSuccess($"Git could not create the branch '{branchName}'. Nothing was changed.");
    }

    public async Task CheckOutRemoteAsync(
        string repositoryPath,
        string localName,
        string remoteBranch,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        RequireNotOption(localName);
        RequireNotOption(remoteBranch);

        // --create, never -C: an existing branch makes Git refuse instead of being reset. Git checks the switch out before
        // it writes the branch, so a refusal over local changes leaves no branch behind. The full ref, because Git would
        // resolve "origin/x" to a local branch of that name first.
        var result = await RunAsync(repositoryPath, executable, ["switch", "--create", localName, "--track", $"refs/remotes/{remoteBranch}"], cancellationToken);
        result.EnsureSuccess($"Git refused to check out '{remoteBranch}', so nothing was changed. If you have local changes that conflict with it, commit or discard them first.");
    }

    public async Task DeleteMergedAsync(
        string repositoryPath,
        string branchName,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        RequireNotOption(branchName);

        // -d. Git's wording for "not fully merged" depends on the user's language, so the message names the usual cause
        // without depending on it; Git's own text is kept in the details. A refusal: the caller may offer the force delete.
        var result = await RunAsync(repositoryPath, executable, ["branch", "-d", "--", branchName], cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new GitCommandException($"Git did not delete '{branchName}', so nothing was changed. The usual reason is that it has commits that are not merged yet (into its upstream, or into the branch you are on). See Details for Git's reason.", result, isRefusal: true);
        }
    }

    public async Task ForceDeleteAsync(
        string repositoryPath,
        string branchName,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        RequireNotOption(branchName);

        // -D: the caller listed the commits this leaves unreachable and the user confirmed. Git still refuses the current
        // branch and one checked out in another worktree.
        var result = await RunAsync(repositoryPath, executable, ["branch", "-D", "--end-of-options", branchName], cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new GitCommandException($"Git did not delete '{branchName}', so nothing was changed. See Details for Git's reason.", result, isRefusal: true);
        }
    }

    public async Task RenameAsync(
        string repositoryPath,
        string oldName,
        string newName,
        bool caseOnly,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        RequireNotOption(oldName);
        RequireNotOption(newName);

        // -M only for a case-only rename: on any other name it would silently overwrite that branch.
        var result = await RunAsync(repositoryPath, executable, ["branch", caseOnly ? "-M" : "-m", "--end-of-options", oldName, newName], cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new GitCommandException($"Git did not rename '{oldName}', so nothing was changed. See Details for Git's reason.", result, isRefusal: true);
        }
    }

    public async Task SetUpstreamAsync(
        string repositoryPath,
        string branchName,
        string? remoteBranch,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        RequireNotOption(branchName);
        if (remoteBranch is not null)
        {
            RequireNotOption(remoteBranch);
        }

        // The full ref, because Git would resolve "origin/x" to a local branch of that name first.
        IReadOnlyList<string> arguments = remoteBranch is null
            ? ["branch", "--unset-upstream", "--end-of-options", branchName]
            : ["branch", $"--set-upstream-to=refs/remotes/{remoteBranch}", "--end-of-options", branchName];
        var result = await RunAsync(repositoryPath, executable, arguments, cancellationToken);
        if (result.ExitCode != 0)
        {
            var what = remoteBranch is null ? $"stop '{branchName}' tracking its upstream" : $"make '{branchName}' track '{remoteBranch}'";
            throw new GitCommandException($"Git did not {what}, so nothing was changed. See Details for Git's reason.", result, isRefusal: true);
        }
    }

    public async Task CreateAtAsync(
        string repositoryPath,
        string branchName,
        BranchStart start,
        bool track,
        bool switchToIt,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        RequireNotOption(branchName);
        RequireNotOption(start.Revision);

        // Never -C / -f. A track flag always, as Git tracks a remote start silently by default. switch checks out before
        // it writes the branch, so a refusal over local changes leaves no branch behind.
        var flag = track && start.IsRemote ? "--track" : "--no-track";
        IReadOnlyList<string> arguments = switchToIt
            ? ["switch", "--create", branchName, flag, "--end-of-options", start.Revision]
            : ["branch", flag, "--end-of-options", branchName, start.Revision];
        var result = await RunAsync(repositoryPath, executable, arguments, cancellationToken);
        if (result.ExitCode != 0)
        {
            var hint = switchToIt ? " If you have local changes that conflict with it, commit or discard them first." : string.Empty;
            throw new GitCommandException($"Git did not create '{branchName}' at {start.Label}, so nothing was changed.{hint} See Details for Git's reason.", result, isRefusal: true);
        }
    }

    // A real branch name cannot start with '-', so such a value can only be an attempt to pass an option.
    private static void RequireNotOption(string branchName)
    {
        if (string.IsNullOrWhiteSpace(branchName) || branchName.StartsWith('-'))
        {
            throw new ArgumentException("That is not a branch name.", nameof(branchName));
        }
    }

    private Task<GitCommandResult> RunAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken) =>
        _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, arguments, cancellationToken);
}
