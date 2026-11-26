using System.Globalization;
using GitGui.Application.Compare;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>The Compare pane's words: the summary and conflict lines, empty states and the per-side notes.</summary>
public static class CompareText
{
    public const string ChooseB = "Choose what to compare with";

    public const string Same = "A and B are the same";

    public const string NoRepository = "Open a repository to compare.";

    /// <summary>"Forked at a1b2c3d · A has 3 commits, B has 5", "Same commit" or "No common history".</summary>
    public static string Summary(CompareResult result) => result.Base switch
    {
        null => "No common history",
        _ when result.A.HeadId == result.B.HeadId => "Same commit",
        { } fork => $"Forked at {Short(fork.BaseId)} · A has {Commits(fork.AheadA)}, B has {fork.AheadB.ToString(CultureInfo.InvariantCulture)}"
    };

    /// <summary>The conflict line, or null when there is no base (the summary already says so).</summary>
    public static string? Conflicts(CompareConflicts conflicts) => conflicts.Check switch
    {
        CompareConflictCheck.TooOldGit => $"No conflict check with this Git (needs {GitCompareSupport.ConflictCheckMinimum})",
        CompareConflictCheck.NoBase => null,
        _ when conflicts.Paths.Count == 0 => "No conflicts if A and B are merged",
        _ => conflicts.Paths.Count == 1 ? "1 file would conflict" : $"{conflicts.Paths.Count} files would conflict"
    };

    /// <summary>What an empty file list means in each view.</summary>
    public static string Empty(CompareView view) => view switch
    {
        CompareView.ASinceBase => "A has no changes since the base",
        CompareView.BSinceBase => "B has no changes since the base",
        _ => "A and B are identical"
    };

    /// <summary>"+ 4 uncommitted" beside a worktree side that has them, else empty.</summary>
    public static string Uncommitted(CompareSide? side) =>
        side is { HasUncommitted: true } ? $"+ {side.UncommittedCount.ToString(CultureInfo.InvariantCulture)} uncommitted" : string.Empty;

    /// <summary>"rounding · feature/limits is in the middle of a rebase", for each side with a paused operation.</summary>
    public static string? Operations(CompareResult result, string titleA, string titleB)
    {
        var notes = new[] { (result.A, titleA), (result.B, titleB) }
            .Where(pair => pair.Item1.Operation != GitOperationKind.None)
            .Select(pair => $"{pair.Item2} is in the middle of {OperationName(pair.Item1.Operation)}")
            .ToArray();
        return notes.Length == 0 ? null : string.Join(". ", notes);
    }

    /// <summary>The diff header's pill: "A ↔ B", "base → A" or "base → B", with the side names.</summary>
    public static string Comparison(CompareView view, string titleA, string titleB) => view switch
    {
        CompareView.ASinceBase => $"base → {titleA}",
        CompareView.BSinceBase => $"base → {titleB}",
        _ => $"{titleA} ↔ {titleB}"
    };

    public static string More(CompareFileList files) =>
        files.Hidden > 0 ? $"and {files.Hidden.ToString(CultureInfo.InvariantCulture)} more (showing the first {GitCompareSupport.MaxFiles})" : string.Empty;

    private static string OperationName(GitOperationKind kind) => kind switch
    {
        GitOperationKind.Merge => "a merge",
        GitOperationKind.Rebase => "a rebase",
        GitOperationKind.CherryPick => "a cherry-pick",
        _ => "a revert"
    };

    private static string Commits(int count) => count == 1 ? "1 commit" : $"{count.ToString(CultureInfo.InvariantCulture)} commits";

    private static string Short(string id) => id[..Math.Min(7, id.Length)];
}

/// <summary>The Compare header's lines for one read (all empty before the first one).</summary>
public sealed record CompareSummary(CompareResult? Result, string TitleA, string TitleB)
{
    public string Text => Result is null ? string.Empty : CompareText.Summary(Result);

    public string? Conflicts => Result is null ? null : CompareText.Conflicts(Result.Conflicts);

    public bool HasConflicts => Result?.Conflicts.Paths.Count > 0;

    public string? Operations => Result is null ? null : CompareText.Operations(Result, TitleA, TitleB);

    public string UncommittedA => CompareText.Uncommitted(Result?.A);

    public string UncommittedB => CompareText.Uncommitted(Result?.B);
}

/// <summary>A row in the Compare file list: the History file row plus the both-sides and would-conflict markers.</summary>
public sealed record CompareFileRowViewModel(CommitFileRowViewModel Row, bool IsBoth, bool IsConflict)
{
    public GitCommitFile File => Row.File;

    public bool HasMarker => IsBoth || IsConflict;

    public string Marker => IsConflict ? "conflict" : IsBoth ? "both" : string.Empty;

    public string MarkerTooltip => IsConflict ? "Would conflict when merged" : IsBoth ? "Changed in A and B since they forked" : string.Empty;
}

/// <summary>A compare file chosen for review; the diff pane loads it through the compare workflow.</summary>
/// <param name="Start">Where the file's history starts from this comparison, or null.</param>
public sealed record CompareFileSelection(CompareFileRequest Request, string Comparison, string Title, FileHistoryStart? Start = null)
{
    /// <summary>The row menu's File history request, or null when the side has no commit.</summary>
    public FileHistoryRequest? HistoryRequest => Start is { } start ? new(Request.File.Path, start, GitGui.Domain.App.FileHistoryView.Diff) : null;

    public FileHistoryRequest? BlameRequest => Start is { } start ? new(Request.File.Path, start, GitGui.Domain.App.FileHistoryView.Blame) : null;
}

/// <summary>
/// Where a Compare file's history starts: the side the view shows (A since base: A; B since
/// base: B; A ↔ B: A when it is the open worktree, else B). The open worktree's side starts at HEAD with the working file;
/// another worktree or a branch at its commit.
/// </summary>
public static class CompareStarts
{
    public static FileHistoryStart? For(CompareResult result, CompareView view, string? openRoot)
    {
        var isOpen = (CompareSideSpec spec) => spec.IsWorktree && string.Equals(spec.Value, openRoot, StringComparison.OrdinalIgnoreCase);
        var useA = view == CompareView.ASinceBase || (view == CompareView.AB && isOpen(result.Request.A));
        var (spec, side) = useA ? (result.Request.A, result.A) : (result.Request.B, result.B);
        return isOpen(spec) ? FileHistoryStart.Head
            : side.HeadId is { } id && FileHistoryStart.IsCommitId(id) ? FileHistoryStart.At(id)
            : null;
    }
}
