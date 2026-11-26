using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// A worktree of the clone in the sidebar (and the repository menu): its short folder name, branch or detached commit, pills
/// (main, locked, missing) and, once read in the background, its uncommitted-file count.
/// </summary>
public sealed partial class WorktreeRow : ObservableObject
{
    /// <summary>●N uncommitted files, or empty when clean or not read yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges))]
    private string _changeText = string.Empty;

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

    /// <summary>Every worktree but the main one can be removed (the open one too).</summary>
    public bool CanRemove => !IsMain && !Worktree.IsBare;

    /// <summary>A missing or bare worktree has no files to compare.</summary>
    public bool CanCompare => !IsMissing && !Worktree.IsBare;

    public string CompareTooltip => IsMissing ? $"The folder {Path} is gone" : Worktree.IsBare ? "A bare worktree has no files to compare" : "Compare with this worktree";

    public string Tooltip => Worktree switch
    {
        { IsMissing: true } => $"{Path} no longer exists. Click to clean up Git's record of it.",
        { IsLocked: true } => $"{Path}\nLocked{(Worktree.LockReason is { } reason ? $": {reason}" : string.Empty)}. Click to open it.",
        _ when IsOpen => $"{Path}\nThe open worktree.",
        _ => $"{Path}\nClick to open it in this window."
    };

    public void SetChanges(GitChangeCount? count) =>
        ChangeText = count is { Total: > 0 } ? $"●{count.Total}" : string.Empty;
}
