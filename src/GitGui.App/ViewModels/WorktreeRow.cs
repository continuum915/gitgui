using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// A worktree of the clone in the sidebar (and the repository menu): its short folder name, branch or detached commit, pills
/// (main, locked, missing, merged) and, once read in the background, its uncommitted-file count and its commits not in the base.
/// </summary>
public sealed partial class WorktreeRow : ObservableObject
{
    /// <summary>●N uncommitted files, or empty when clean or not read yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    private string _changeText = string.Empty;

    /// <summary>The branch measured against the base, or null when there is nothing to show or it is not read yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BaseLabel), nameof(IsMerged), nameof(Tooltip))]
    private WorktreeBaseText? _base;

    public WorktreeRow(GitWorktree worktree, string? mainRoot, bool isOpen)
    {
        Worktree = worktree;
        IsOpen = isOpen;
        Name = SidebarBranchRow.ShortWorktreeName(worktree.Path, worktree.IsMain ? null : mainRoot);
    }

    public GitWorktree Worktree { get; }

    public string Path => Worktree.Path;

    public string Name { get; }

    public bool IsOpen { get; }

    public string BranchText => Worktree switch
    {
        { Branch: { } branch } => branch,
        { IsBare: true } => "bare",
        { HeadId.Length: >= 7 } => $"detached at {Worktree.HeadId[..7]}",
        _ => "detached"
    };

    public bool IsMain => Worktree.IsMain;

    public bool IsLocked => Worktree.IsLocked;

    public bool IsMissing => Worktree.IsMissing;

    public bool HasChanges => ChangeText.Length > 0;

    /// <summary>"3 not in main" beside the branch (never trimmed: a long branch name is), or empty; merged shows a pill instead.</summary>
    public string BaseLabel => Base is { IsMerged: false } text ? text.Short : string.Empty;

    public bool IsMerged => Base?.IsMerged == true;

    /// <summary>Every worktree but the main one can be removed (the open one too).</summary>
    public bool CanRemove => !IsMain && !Worktree.IsBare;

    /// <summary>A missing or bare worktree has no files to compare.</summary>
    public bool CanCompare => !IsMissing && !Worktree.IsBare;

    public string CompareTooltip => IsMissing ? $"The folder {Path} is gone" : Worktree.IsBare ? "A bare worktree has no files to compare" : "Compare with this worktree";

    public string Tooltip => Base is { } text ? $"{StateTooltip}\n{text.Explanation}" : StateTooltip;

    private string StateTooltip => Worktree switch
    {
        { IsMissing: true } => $"{Path} no longer exists. Click to clean up Git's record of it.",
        { IsLocked: true } => $"{Path}\nLocked{(Worktree.LockReason is { } reason ? $": {reason}" : string.Empty)}. Click to open it.",
        _ when IsOpen => $"{Path}\nThe open worktree.",
        _ => $"{Path}\nClick to open it in this window."
    };

    public void SetChanges(GitChangeCount? count) =>
        ChangeText = count is { Total: > 0 } ? $"●{count.Total}" : string.Empty;

    public void SetBase(GitBaseDistances? distances) => Base = WorktreeBaseText.For(distances, Worktree);
}
