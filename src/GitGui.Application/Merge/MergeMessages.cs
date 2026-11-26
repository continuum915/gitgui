using GitGui.Domain.Git;

namespace GitGui.Application.Merge;

/// <summary>What a finished merge says in its toast.</summary>
public static class MergeMessages
{
    public static string Message(MergeResult result, MergeIntent intent, string current)
    {
        var source = intent.SourceName;
        return result.Outcome switch
        {
            MergeOutcome.FastForwarded => $"Fast-forwarded {current} to {source} · {Count(intent.Preview.CommitCount, "commit")}",
            MergeOutcome.Committed => $"Merged {source} into {current}",
            MergeOutcome.Squashed => $"Squashed {source} · the changes are staged, commit them to finish",
            MergeOutcome.Conflicted => $"Merge of {source} stopped · {Count(result.ConflictPaths.Count, "file")} {(result.ConflictPaths.Count == 1 ? "has" : "have")} conflicts",
            MergeOutcome.Stopped => $"Merged {source} into {current}, but Git stopped before committing",
            _ => $"{current} already contains {source}. Nothing was changed."
        };
    }

    /// <summary>The parts that need the user's attention; a toast with any of these is a warning.</summary>
    public static IReadOnlyList<string> Warnings(MergeResult result)
    {
        var warnings = new List<string>();
        if (result.Outcome == MergeOutcome.Conflicted)
        {
            warnings.Add("Resolve them in your merge tool and mark them resolved, then commit the merge.");
        }

        if (result.Outcome == MergeOutcome.Stopped)
        {
            warnings.Add("Commit the merge to finish it (a hook may have stopped it).");
        }

        if (result.AutostashConflicted)
        {
            warnings.Add($"Your uncommitted changes conflicted in {Count(result.ConflictPaths.Count, "file")} when they were put back. They are also kept as a stash.");
        }

        return warnings;
    }

    public static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
}
