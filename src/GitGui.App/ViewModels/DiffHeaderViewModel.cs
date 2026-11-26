using System.Windows.Input;
using GitGui.Application.History;
using GitGui.Domain.App;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The strip above a diff: status letter, folder and bold file name, a side pill (STAGED / UNSTAGED, or the commit
/// for History), and the file actions that apply (stage/unstage and discard for Changes; none for History).
/// </summary>
public sealed class DiffHeaderViewModel
{
    private DiffHeaderViewModel(string path, string? originalPath, GitFileState state, string side)
    {
        var slash = path.LastIndexOf('/');
        Name = path[(slash + 1)..];
        Folder = slash < 0 ? string.Empty : path[..(slash + 1)];
        RenamedFrom = originalPath is null ? string.Empty : $"{originalPath} → ";
        State = state;
        Side = side;
        Path = path;
    }

    /// <summary>A file in the Changes lists; its row's commands become the header's buttons.</summary>
    public static DiffHeaderViewModel For(ChangeEntryViewModel entry) =>
        new(entry.Path, entry.OriginalPath, entry.State, SideOf(entry))
        {
            Entry = entry,
            IsConflict = entry.IsConflict,
            Start = FileHistoryStart.Head
        };

    /// <summary>A file as it changed in a commit; the pill names the commit.</summary>
    public static DiffHeaderViewModel For(CommitFileRequest request) =>
        new(request.File.Path, request.File.OriginalPath, request.File.State, request.CommitId[..Math.Min(7, request.CommitId.Length)])
        {
            Start = FileHistoryStart.IsCommitId(request.CommitId) ? FileHistoryStart.At(request.CommitId) : null
        };

    /// <summary>A file in Compare; the pill names the comparison ("rounding ↔ main", "base → rounding").</summary>
    public static DiffHeaderViewModel For(CompareFileSelection selection) =>
        new(selection.Request.File.Path, selection.Request.File.OriginalPath, selection.Request.File.State, selection.Comparison) { Start = selection.Start };

    /// <summary>A row of the File tab; the pill names the commit, or UNCOMMITTED.</summary>
    public static DiffHeaderViewModel For(FileRevisionSelection selection) =>
        new(selection.Row.File.Path, selection.Row.File.OriginalPath, selection.Row.File.State, selection.Row.IsUncommitted ? "UNCOMMITTED" : selection.Row.Hash);

    /// <summary>A file as a stash saved it; the pill names the stash.</summary>
    public static DiffHeaderViewModel For(StashFileSelection selection) =>
        new(selection.File.File.Path, selection.File.File.OriginalPath, selection.File.File.State, selection.Stash.Ref)
        {
            Start = selection.Stash.ParentIds.FirstOrDefault() is { } stashBase && FileHistoryStart.IsCommitId(stashBase) ? FileHistoryStart.At(stashBase) : null
        };

    public string Name { get; }

    /// <summary>The file's path (after a rename, the new one).</summary>
    public string Path { get; }

    /// <summary>Where this file's history starts when opened from here, or null for no History/Blame buttons.</summary>
    public FileHistoryStart? Start { get; private init; }

    public bool HasFileHistory => Start is not null;

    /// <summary>The History button's request: the File tab on Diff.</summary>
    public FileHistoryRequest? HistoryRequest => Start is { } start ? new(Path, start, FileHistoryView.Diff) : null;

    /// <summary>The Blame button's request: the File tab on Blame.</summary>
    public FileHistoryRequest? BlameRequest => Start is { } start ? new(Path, start, FileHistoryView.Blame) : null;

    public string HistoryName => $"File history of {Name}";

    public string BlameName => $"Blame {Name}";

    /// <summary>The folder with a trailing slash, shown dim before the name.</summary>
    public string Folder { get; }

    /// <summary>"old/path → " for a rename, shown dim before the folder.</summary>
    public string RenamedFrom { get; }

    public string Side { get; }

    public string Badge => IsConflict ? "!" : State switch
    {
        GitFileState.Added => "A",
        GitFileState.Deleted => "D",
        GitFileState.Renamed => "R",
        GitFileState.Copied => "C",
        GitFileState.Untracked => "?",
        _ => "M"
    };

    public bool IsModified => !IsConflict && State is GitFileState.Modified;

    public bool IsAdded => !IsConflict && State is GitFileState.Added or GitFileState.Copied or GitFileState.Untracked;

    public bool IsDeleted => !IsConflict && State is GitFileState.Deleted;

    public bool IsRenamed => !IsConflict && State is GitFileState.Renamed;

    public bool IsConflict { get; private init; }

    /// <summary>"Stage file" / "Unstage file", or null when the header offers no staging (History, conflicts).</summary>
    public string? ToggleLabel => Entry?.ActionLabel is { } label ? $"{label} file" : null;

    public bool HasToggle => ToggleLabel is not null;

    public ICommand? ToggleCommand => Entry?.Command;

    public bool IsStagedSide => Entry?.IsStagedSide == true;

    public bool IsWorkingSide => Entry?.IsWorkingSide == true;

    public ICommand? DiscardCommand => Entry?.DiscardCommand;

    public bool CanDiscard => Entry?.CanDiscard == true;

    /// <summary>The Changes row behind this header, passed as the command parameter.</summary>
    public ChangeEntryViewModel? Entry { get; private init; }

    private GitFileState State { get; }

    private static string SideOf(ChangeEntryViewModel entry) => entry.Section switch
    {
        ChangeSection.Staged => "STAGED",
        ChangeSection.Conflict => "CONFLICT",
        _ => "UNSTAGED"
    };
}
