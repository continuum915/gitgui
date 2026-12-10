using System.Windows.Input;
using GitGui.Application.Changes;
using GitGui.Application.Diff;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

public enum ChangeSection
{
    Working,
    Staged,
    Conflict
}

/// <summary>A reviewed comparison plus the title shown above its diff.</summary>
public sealed record ComparisonSelection(DiffRequest Request, string Title)
{
    /// <summary>The Changes row that was selected, so the diff header can offer its actions.</summary>
    public ChangeEntryViewModel? Entry { get; init; }
}

/// <summary>One row in a changes list. A file with staged and unstaged changes has a row in each section.</summary>
public sealed class ChangeEntryViewModel
{
    private readonly GitFileStatus _file;

    public ChangeEntryViewModel(GitFileStatus file, ChangeSection section, RepositorySnapshot snapshot, ICommand? command, ICommand? discard = null)
    {
        _file = file;
        Path = file.Path;
        Section = section;
        Command = command;
        DiscardCommand = section == ChangeSection.Working && DiscardWorkflow.CanDiscard(file) ? discard : null;

        var side = section == ChangeSection.Staged ? GitDiffSide.Staged : GitDiffSide.WorkingTree;
        Comparison = new ComparisonSelection(
            new DiffRequest(snapshot.Session.Id, snapshot.Revision, file.Path, side),
            $"{file.Path}  -  {Describe(section, file)}") { Entry = this };
    }

    /// <summary>The status line this entry shows.</summary>
    public GitFileStatus File => _file;

    public string Path { get; }

    public ChangeSection Section { get; }

    /// <summary>The status letter: M, A, D, R, C, ? (untracked) or ! (conflict).</summary>
    public string Badge => Section == ChangeSection.Conflict ? "!" : BadgeFor(State);

    /// <summary>The file name, shown in full weight; <see cref="Folder"/> is shown dim after it.</summary>
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];

    public string Folder => Path.LastIndexOf('/') is var slash and >= 0 ? Path[..slash] : string.Empty;

    /// <summary>True when the row is listed under its folder in the tree view, so <see cref="Folder"/> is not repeated.</summary>
    public bool InTree { get; set; }

    /// <summary>How deep the row sits in the tree view (set while the rows are laid out); 0 in the flat list.</summary>
    public int Depth { get; set; }

    /// <summary>The tree view's indent; files line up with the names of sibling folders.</summary>
    public double Indent => InTree ? (Depth * ChangeTree.IndentStep) + ChangeTree.FileOffset : 0;

    public bool ShowsFolder => !InTree;

    /// <summary>The full path, or "old → new" for a staged rename.</summary>
    public string Tooltip => _file.OriginalPath is { } original && IsStagedSide ? $"{original} → {Path}" : Path;

    /// <summary>The file has both staged and unstaged changes, so it is listed in both sections.</summary>
    public bool IsPartial => !IsConflict && _file.HasStagedChange && _file.HasWorkingTreeChange;

    /// <summary>"Stage" or "Unstage": the row's hover action, or null for a conflicted file.</summary>
    public string? ActionLabel => Section switch { ChangeSection.Working => "Stage", ChangeSection.Staged => "Unstage", _ => null };

    /// <summary>The hover button's accessible name: "Stage src/a.cs" or "Unstage src/a.cs".</summary>
    public string? ActionName => ActionLabel is { } label ? $"{label} {Path}" : null;

    /// <summary>Stage or Unstage for this one file (the diff header's button).</summary>
    public ICommand? Command { get; }

    /// <summary>The row's hover button: like <see cref="Command"/>, but for every selected row when this is one of several.</summary>
    public ICommand? RowCommand { get; init; }

    /// <summary>Set only for unstaged tracked files that can be discarded; the row hides its Discard button otherwise.</summary>
    public ICommand? DiscardCommand { get; }

    public bool CanDiscard => DiscardCommand is not null;

    public bool IsStagedSide => Section == ChangeSection.Staged;

    public bool IsWorkingSide => Section == ChangeSection.Working;

    // Colour classes for the status letter.
    public bool IsModified => Kind is GitFileState.Modified;

    public bool IsAdded => Kind is GitFileState.Added or GitFileState.Copied or GitFileState.Untracked;

    public bool IsDeleted => Kind is GitFileState.Deleted;

    public bool IsRenamed => Kind is GitFileState.Renamed;

    public bool IsConflict => Section == ChangeSection.Conflict;

    /// <summary>A conflicted row's "1/2" and unsaved dot from the conflict editor; null for other rows.</summary>
    public ConflictRowState? ConflictRow { get; set; }

    public ComparisonSelection Comparison { get; }

    private GitFileState Kind => IsConflict ? GitFileState.UpdatedButUnmerged : State;

    /// <summary>The state on this row's side: the index for Staged, the working tree otherwise.</summary>
    public GitFileState State => IsStagedSide ? _file.IndexState : _file.WorkTreeState;

    /// <summary>The path before a staged rename, else null.</summary>
    public string? OriginalPath => IsStagedSide ? _file.OriginalPath : null;

    private static string BadgeFor(GitFileState state) => state switch
    {
        GitFileState.Modified => "M",
        GitFileState.Added => "A",
        GitFileState.Deleted => "D",
        GitFileState.Renamed => "R",
        GitFileState.Copied => "C",
        GitFileState.Untracked => "?",
        _ => "-"
    };

    private static string Describe(ChangeSection section, GitFileStatus file) => section switch
    {
        ChangeSection.Staged => "staged (HEAD to index)",
        ChangeSection.Conflict => "unresolved conflict",
        _ => file.IsUntracked ? "untracked file (new)" : "working tree (index to disk)"
    };
}
