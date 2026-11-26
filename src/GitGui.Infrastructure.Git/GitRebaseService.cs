using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Previews and runs plain rebases of HEAD, and continues or skips a paused rebase, cherry-pick or revert. Results are
/// classified from the exit code, HEAD before and after, the operation's state files and unmerged entries, so they do
/// not depend on Git's language.
/// </summary>
public sealed class GitRebaseService : IGitRebaseService
{
    private readonly IGitProcessRunner _processRunner;

    public GitRebaseService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public Task<RebasePreview> PreviewAsync(
        string repositoryPath,
        string ontoRef,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default) =>
        RebasePreviewReader.ReadAsync(Git(repositoryPath, executable, cancellationToken), ontoRef);

    public Task<RebaseCommits> ReadCommitsAsync(
        string repositoryPath,
        string ontoRef,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default) =>
        Git(repositoryPath, executable, cancellationToken).ResolveAsync(ontoRef);

    public async Task<RebaseResult> RebaseAsync(
        string repositoryPath,
        RebaseRequest request,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        var git = Git(repositoryPath, executable, cancellationToken);
        var heads = await git.ResolveAsync(request.OntoRef);
        var fastForward = await git.IsAncestorAsync(heads.HeadId, heads.OntoId);
        var total = fastForward
            ? 0
            : await git.CountAsync("--cherry-pick", "--right-only", "--no-merges", $"{heads.OntoId}...{heads.HeadId}");
        var before = new RebaseOutcomeReader.Before(heads.HeadId, -1, await git.CommitIdAsync("refs/stash"), total)
        {
            AutoStash = request.AutoStash,
            RewritesUpstream = !fastForward &&await git.RewritesUpstreamAsync(heads.HeadId, heads.OntoId, string.Empty)
        };

        var arguments = RebaseCommand.Arguments(
            request,
            await git.RefArgumentAsync(request.OntoRef),
            GitRebaseSupport.CanUpdateRefs(executable.Version));
        var result = await git.RunAsync(arguments);
        var outcome = await RebaseOutcomeReader.ClassifyAsync(git, before, result, "rebase");
        return outcome.Outcome == RebaseOutcome.Replayed && fastForward
            ? outcome with { Outcome = RebaseOutcome.FastForwarded, RewroteUpstreamCommits = false }
            : outcome;
    }

    public Task<RebaseResult> ContinueAsync(
        string repositoryPath,
        GitOperationKind kind,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default) =>
        StepAsync(Git(repositoryPath, executable, cancellationToken), kind, "--continue");

    public Task<RebaseResult> SkipAsync(
        string repositoryPath,
        GitOperationKind kind,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default) =>
        StepAsync(Git(repositoryPath, executable, cancellationToken), kind, "--skip");

    private RebaseGit Git(string root, GitExecutableInfo executable, CancellationToken token) => new(_processRunner, root, executable, token);

    private static async Task<RebaseResult> StepAsync(RebaseGit git, GitOperationKind kind, string option)
    {
        var action = option == "--skip" ? $"skip this commit of the {kind.Noun()}" : $"continue the {kind.Noun()}";
        return kind switch
        {
            GitOperationKind.Rebase => await StepRebaseAsync(git, option, action),
            GitOperationKind.CherryPick or GitOperationKind.Revert => await StepSequenceAsync(git, kind, option, action),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), $"There is no {kind.Noun()} step to {option[2..]}.")
        };
    }

    private static async Task<RebaseResult> StepRebaseAsync(RebaseGit git, string option, string action)
    {
        var folder = await git.RebaseFolderAsync() ?? throw NotInProgress(GitOperationKind.Rebase);
        var head = await git.CommitIdAsync("HEAD") ?? string.Empty;
        var (step, total) = RebaseGit.Progress(folder);
        var original = RebaseGit.ReadState(folder, "orig-head");
        var onto = RebaseGit.ReadState(folder, "onto");
        var branch = OperationFiles.BranchName(RebaseGit.ReadState(folder, "head-name"));
        var before = new RebaseOutcomeReader.Before(head, step, await git.CommitIdAsync("refs/stash"), total)
        {
            AutoStash = File.Exists(Path.Combine(folder, "autostash")),
            RewritesUpstream = original is not null && onto is not null && branch is not null
                && await git.RewritesUpstreamAsync(original, onto, branch)
        };

        if (option == "--skip")
        {
            RebaseGit.DropSkippedMessage(folder);
        }

        var result = await git.RunWithoutEditorAsync(["rebase", option]);
        return await RebaseOutcomeReader.ClassifyAsync(git, before, result, action);
    }

    /// <summary>
    /// A cherry-pick or revert step. A Continue on a commit left with nothing to commit exits non-zero without moving HEAD;
    /// that is <see cref="RebaseOutcome.Empty"/> (Skip goes on), not a refusal.
    /// </summary>
    private static async Task<RebaseResult> StepSequenceAsync(RebaseGit git, GitOperationKind kind, string option, string action)
    {
        var before = await SequenceOutcomeReader.BeforeStepAsync(git, kind) ?? throw NotInProgress(kind);
        var result = await git.RunWithoutEditorAsync([kind.Noun(), option]);
        return await SequenceOutcomeReader.ClassifyAsync(git, before, result, action);
    }

    private static GitCommandException NotInProgress(GitOperationKind kind) =>
        new($"There is no {kind.Noun()} in progress any more. Refresh to see the repository's state.", new GitCommandResult(1, string.Empty, string.Empty), isRefusal: true);
}
