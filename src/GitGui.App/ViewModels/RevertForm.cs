using GitGui.Application.Merge;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Body of the revert confirmation: what the new commit does, the commit's files, the
/// one-step conflict preview, a merge's "revert this revert" note, the leftover-list callout and the dirty-tree note.
/// Everything was read before the dialog opened, so it does not change while it is shown.
/// </summary>
public sealed class RevertForm
{
    private const int FileLimit = 12;

    public RevertForm(RevertPreview preview, IReadOnlyList<GitCommitFile> files, string current, bool isDirty)
    {
        Preview = preview;
        Current = current;
        Files = files.Take(FileLimit).Select(file => new CommitFileRowViewModel(file)).ToList();
        MoreFiles = files.Count > FileLimit ? $"and {files.Count - FileLimit} more" : null;
        DirtyNote = isDirty
            ? "You have uncommitted changes. They stay as they are; if the revert changes one of those files, Git refuses and nothing changes."
            : null;
    }

    public RevertPreview Preview { get; }

    /// <summary>The branch the commit is added to ("main", "detached HEAD (a1b2c3d)").</summary>
    public string Current { get; }

    public string Title => $"Revert {Preview.Commit.ShortId} {Preview.Commit.Subject}?";

    /// <summary>"Undo the merge of feature into main" for a merge; null for an ordinary commit.</summary>
    public string? MergeLine => Preview.IsMerge ? $"Undo the merge of {Preview.MergedName} into {Current}" : null;

    public string Explanation => Preview.IsMerge
        ? $"Adds a new commit to {Current} that undoes the changes the merge brought in, keeping its first parent's side. The merge stays in history."
        : $"Adds a new commit to {Current} that undoes this commit's changes. The original stays in history.";

    public Callout? MergeNote => Preview.IsMerge
        ? new Callout(CalloutKind.Info, "Merging that branch again later won't bring these changes back unless you revert this revert.")
        : null;

    public string FilesTitle => Preview.IsMerge ? "Files the merge changed (against its first parent)" : "Files this commit changed";

    public IReadOnlyList<CommitFileRowViewModel> Files { get; }

    public string? MoreFiles { get; }

    public bool HasConflict => Preview.StopsAt is not null;

    /// <summary>"Reverting conflicts in 2 files", "No conflicts expected", or why there is no prediction.</summary>
    public string CheckLine => Preview switch
    {
        { StopsAt: { } stop } => $"Reverting conflicts in {MergeMessages.Count(stop.Paths.Count, "file")}. You resolve them in the conflict editor, then Continue.",
        { UnknownReason: { } reason } => reason,
        _ => "No conflicts expected"
    };

    public IReadOnlyList<string> ConflictPaths => MergePreviewText.Capped(Preview.StopsAt?.Paths ?? []);

    public Callout? LeftoverCallout => Preview.HasLeftover
        ? new Callout(CalloutKind.Info, "An earlier cherry-pick or revert left a list of commits behind. Starting clears it.")
        : null;

    public string? DirtyNote { get; }

    public RevertRequest Request => new(Preview.Commit.Id, Preview.IsMerge ? 1 : null) { ClearLeftover = Preview.HasLeftover };

    /// <summary><c>git revert --no-edit [-m 1] a1b2c3d</c>, the id shortened.</summary>
    public string Command => "git " + string.Join(' ', CommitActionCommand.Revert(Request)
        .Select(argument => argument == Preview.Commit.Id ? Preview.Commit.ShortId : argument));
}
