using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Classifies a cherry-pick or revert run, Continue or Skip from the repository's state: exit code, HEAD before and after,
/// CHERRY_PICK_HEAD / REVERT_HEAD, <c>sequencer/todo</c>, unmerged entries and the index, never Git's text.
/// </summary>
public static class SequenceOutcomeReader
{
    /// <summary>
    /// What the classification compares against. <see cref="Marker"/> is the commit CHERRY_PICK_HEAD / REVERT_HEAD named
    /// before (null for a new run). <see cref="Total"/> is how many commits a new run applies; 0 for Continue and Skip,
    /// whose sequence length Git does not record.
    /// </summary>
    public sealed record Before(GitOperationKind Kind, string? Head, string? Marker, int Total)
    {
        public bool IsStart => Marker is null;
    }

    /// <summary>
    /// The state after Git exited. <see cref="Remaining"/>: commits after the paused one (<c>sequencer/todo</c>);
    /// <see cref="Added"/>: commits between the old and new HEAD.
    /// </summary>
    public sealed record After(string? Head, string? Marker, IReadOnlyList<string> Conflicts)
    {
        public bool HasStagedChanges { get; init; }

        public int Remaining { get; init; }

        public int Added { get; init; }
    }

    public static string MarkerName(GitOperationKind kind) => kind == GitOperationKind.CherryPick ? "CHERRY_PICK_HEAD" : "REVERT_HEAD";

    /// <summary>
    /// The result, or a refusal when Git exited non-zero and nothing moved. A commit paused with no conflicts and nothing
    /// staged is <see cref="RebaseOutcome.Empty"/>, even when it is the same commit a Continue was asked to commit.
    /// </summary>
    public static RebaseResult Classify(Before before, After after, GitCommandResult result, string action)
    {
        if (after.Marker is null)
        {
            return Finished(before, after, result, action);
        }

        var empty = after.Conflicts.Count == 0 && !after.HasStagedChanges;
        if (result.ExitCode != 0 && after.Head == before.Head && after.Marker == before.Marker && !empty)
        {
            throw RebaseText.Refusal(result, action);
        }

        var (step, total) = before.Total > 0 ? (before.Total - after.Remaining, before.Total) : (0, 0);
        return new RebaseResult(empty ? RebaseOutcome.Empty : RebaseOutcome.Stopped, step, total, after.Conflicts) { Added = after.Added };
    }

    /// <summary>The state before a Continue or Skip; null when <paramref name="kind"/> is not paused.</summary>
    internal static async Task<Before?> BeforeStepAsync(RebaseGit git, GitOperationKind kind) =>
        await git.CommitIdAsync(MarkerName(kind)) is { } marker
            ? new Before(kind, await git.CommitIdAsync("HEAD"), marker, 0)
            : null;

    internal static async Task<RebaseResult> ClassifyAsync(RebaseGit git, Before before, GitCommandResult result, string action) =>
        Classify(before, await ReadAfterAsync(git, before), result, action);

    private static async Task<After> ReadAfterAsync(RebaseGit git, Before before)
    {
        var head = await git.CommitIdAsync("HEAD");
        var marker = await git.CommitIdAsync(MarkerName(before.Kind));
        var added = before.Head is null || head is null || before.Head == head || !await git.IsAncestorAsync(before.Head, head)
            ? 0
            : await git.CountAsync($"{before.Head}..{head}");
        if (marker is null)
        {
            return new After(head, null, []) { Added = added };
        }

        var staged = (await git.RunAsync(["diff-index", "--cached", "--quiet", "HEAD", "--"])).ExitCode != 0;
        var todo = await git.GitPathAsync("sequencer") is { } folder ? RebaseGit.ReadState(folder, "todo") : null;
        return new After(head, marker, await git.UnmergedPathsAsync())
        {
            HasStagedChanges = staged,
            Remaining = OperationFiles.SequencerRemaining(todo, marker),
            Added = added
        };
    }

    /// <summary>No commit is paused: the sequence finished, Git refused before changing anything, or it gave up part-way.</summary>
    private static RebaseResult Finished(Before before, After after, GitCommandResult result, string action)
    {
        if (result.ExitCode == 0)
        {
            var outcome = before.IsStart && after.Head == before.Head ? RebaseOutcome.UpToDate : RebaseOutcome.Replayed;
            return new RebaseResult(outcome, before.Total, before.Total, []) { Added = after.Added };
        }

        if (after.Head == before.Head)
        {
            throw RebaseText.Refusal(result, action);
        }

        // For example a later commit would overwrite a dirty file: Git stops between commits without pausing on one.
        var added = after.Added == 1 ? "1 commit" : $"{after.Added} commits";
        throw new GitCommandException($"Git stopped the {before.Kind.Noun()} after adding {added}. The rest was not applied; see the details.", result);
    }
}
