using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Classifies a rebase, Continue or Skip from the repository's state (exit code, HEAD before and after, the rebase
/// folder, unmerged entries, the stash ref), not Git's text. Shared by plain and interactive rebase.
/// </summary>
internal static class RebaseOutcomeReader
{
    public static async Task<RebaseResult> ClassifyAsync(RebaseGit git, Before before, GitCommandResult result, string action)
    {
        var folder = await git.RebaseFolderAsync();
        var conflicts = await git.UnmergedPathsAsync();
        var after = await git.CommitIdAsync("HEAD");
        if (folder is not null)
        {
            return Paused(folder, before, result, after, conflicts, action);
        }

        await RebaseMessageFolders.RemoveAsync(git);

        // Restoring the autostash after the last step conflicted: Git keeps it as a new stash entry and leaves those paths unmerged.
        var autostashConflicted = before.AutoStash && await git.CommitIdAsync("refs/stash") != before.Stash;
        if (before.Failed(result, after) && !autostashConflicted)
        {
            throw RebaseText.Refusal(result, action);
        }

        var outcome = after == before.Head && before.Step < 0 ? RebaseOutcome.UpToDate : RebaseOutcome.Replayed;
        return new RebaseResult(outcome, before.Total, before.Total, autostashConflicted ? conflicts : [])
        {
            AutostashConflicted = autostashConflicted,
            RewroteUpstreamCommits = outcome == RebaseOutcome.Replayed && before.RewritesUpstream
        };
    }

    /// <summary>Still paused: a refusal when the step did not move, else stopped at a conflict or an edit step.</summary>
    private static RebaseResult Paused(string folder, Before before, GitCommandResult result, string? after, IReadOnlyList<string> conflicts, string action)
    {
        var (step, total) = RebaseGit.Progress(folder);
        if (before.Failed(result, after) && step == before.Step)
        {
            throw RebaseText.Refusal(result, action);
        }

        var editStop = conflicts.Count == 0 && File.Exists(Path.Combine(folder, "amend"));
        return new RebaseResult(editStop ? RebaseOutcome.EditStopped : RebaseOutcome.Stopped, step, total, conflicts);
    }

    /// <summary>
    /// What the classification compares against. <see cref="Step"/> is -1 for a new rebase (it cannot be refused by a
    /// step that did not move), else the paused step.
    /// </summary>
    public sealed record Before(string Head, int Step, string? Stash, int Total)
    {
        public bool AutoStash { get; init; } = true;

        public bool RewritesUpstream { get; init; }

        /// <summary>Git exited non-zero and HEAD did not move.</summary>
        public bool Failed(GitCommandResult result, string? headAfter) => result.ExitCode != 0 && headAfter == Head;
    }
}
