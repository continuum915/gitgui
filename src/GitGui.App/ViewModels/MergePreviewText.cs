using GitGui.Application.Merge;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>The merge dialog's preview line and alert for a preview and mode.</summary>
public static class MergePreviewText
{
    /// <summary>At most this many conflicted paths are listed; the rest are counted.</summary>
    public const int PathLimit = 8;

    public static string Line(MergePreview preview, MergeMode mode, string current, string source, string gitVersion)
    {
        var commits = MergeMessages.Count(preview.CommitCount, "commit");
        return preview.Kind switch
        {
            MergePreviewKind.UpToDate => $"Already up to date: {current} contains {source}.",
            MergePreviewKind.Unrelated => $"{source} shares no history with {current}.",
            MergePreviewKind.Conflicts => $"Conflicts in {MergeMessages.Count(preview.ConflictPaths.Count, "file")} · {commits}",
            MergePreviewKind.Unknown => $"{commits} · no conflict preview with Git {gitVersion} (needs {GitMergeSupport.ConflictPreviewMinimum})",
            _ when mode == MergeMode.Squash => $"{commits} staged as one change · no merge commit",
            MergePreviewKind.FastForward when mode == MergeMode.NoFastForward => $"Merge commit · {commits} (a fast-forward was possible)",
            MergePreviewKind.FastForward => $"Fast-forward · {commits}",
            _ => $"Clean merge · {commits}, creates a merge commit"
        };
    }

    /// <summary>Something the user should know before merging, or null. It never blocks the merge (warn, don't restrict).</summary>
    public static string? Alert(MergePreview preview, MergeMode mode)
    {
        if (preview.Kind == MergePreviewKind.Unrelated)
        {
            return "Git refuses to merge branches without a common history.";
        }

        if (mode == MergeMode.FastForwardOnly && preview.Kind is not (MergePreviewKind.FastForward or MergePreviewKind.UpToDate))
        {
            return "The branches have diverged, so a fast-forward is not possible: Git will refuse. Choose another mode.";
        }

        return preview.Kind == MergePreviewKind.Conflicts
            ? "The merge will stop with conflicts for you to resolve in your merge tool. You can abort it to go back."
            : null;
    }

    /// <summary>The conflicted paths to list, with "and N more" when there are too many.</summary>
    public static IReadOnlyList<string> Paths(MergePreview preview) => Capped(preview.ConflictPaths);

    /// <summary><paramref name="paths"/>, or the first <see cref="PathLimit"/> and "and N more".</summary>
    public static IReadOnlyList<string> Capped(IReadOnlyList<string> paths) =>
        paths.Count <= PathLimit ? paths : [.. paths.Take(PathLimit), $"and {paths.Count - PathLimit} more"];
}
