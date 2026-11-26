using GitGui.Application.Merge;
using GitGui.Domain.Git;

namespace GitGui.Application.Rebase;

/// <summary>What a rebase, Continue or Skip says in its toast.</summary>
public static class RebaseMessages
{
    public static string Message(RebaseResult result, string current, string onto, int fastForwardCount = 0) => result.Outcome switch
    {
        RebaseOutcome.FastForwarded => $"Fast-forwarded {current} to {onto} · {MergeMessages.Count(fastForwardCount, "commit")}",
        RebaseOutcome.Replayed => $"Rebased {current} onto {onto} · {MergeMessages.Count(result.Total, "commit")} replayed",
        RebaseOutcome.Stopped => $"Rebase stopped at commit {result.Step} of {result.Total} · {Conflicts(result)}",
        RebaseOutcome.EditStopped => Stopped(result, GitOperationKind.Rebase),
        _ => $"{current} already contains {onto}. Nothing was changed."
    };

    /// <summary>"Stopped at commit 3 of 4 · 1 file has conflicts", for a Continue or Skip that stopped again.</summary>
    public static string Stopped(RebaseResult result, GitOperationKind kind) => result.Outcome == RebaseOutcome.EditStopped
        ? $"Stopped to edit at step {result.Step} of {result.Total}"
        : result.Total > 0
        ? $"Stopped at commit {result.Step} of {result.Total} · {Conflicts(result)}"
        : $"The {kind.Noun()} stopped at the next commit · {Conflicts(result)}";

    /// <summary>A Skip that finished: "Rebased feature onto main · skipped a1b2c3d", or "Skipped a1b2c3d · the cherry-pick is finished".</summary>
    public static string Skipped(GitOperationProgress operation)
    {
        var left = operation.CurrentCommitId is { Length: >= 7 } id ? id[..7] : operation.Source ?? "the commit";
        return operation.Kind == GitOperationKind.Rebase
            ? $"Rebased {operation.Branch ?? "detached HEAD"} onto {operation.Onto ?? "the new base"} · skipped {left}"
            : $"Skipped {left} · the {operation.Kind.Noun()} is finished";
    }

    /// <summary>A cherry-pick or revert paused at a commit with nothing left to commit: "a1b2c3d has no changes left after your resolution".</summary>
    public static string Empty(GitOperationProgress operation)
    {
        var commit = operation.CurrentCommitId is { Length: >= 7 } id ? id[..7] : operation.Source ?? "This commit";
        return $"{commit} has no changes left after your resolution";
    }

    /// <summary>The parts that need the user's attention; a toast with any of these is a warning.</summary>
    public static IReadOnlyList<string> Warnings(RebaseResult result)
    {
        var warnings = new List<string>();
        if (result.Outcome == RebaseOutcome.Stopped)
        {
            warnings.Add("Resolve them and mark them resolved, then Continue from the bar above. Abort goes back to where you started.");
        }

        if (result.Outcome == RebaseOutcome.EditStopped)
        {
            warnings.Add("Change files and stage them, then Continue from the bar above to add them to this commit.");
        }

        if (result.Outcome == RebaseOutcome.Empty)
        {
            warnings.Add("Nothing to commit: Skip it from the bar above to go on, or Abort to go back to where you started.");
        }

        if (result.AutostashConflicted)
        {
            warnings.Add($"Your uncommitted changes conflicted in {MergeMessages.Count(result.ConflictPaths.Count, "file")} when they were put back. They are also kept as a stash.");
        }

        return warnings;
    }

    private static string Conflicts(RebaseResult result) => result.ConflictPaths.Count switch
    {
        0 => "no conflicts",
        1 => "1 file has conflicts",
        var count => $"{count} files have conflicts"
    };
}
