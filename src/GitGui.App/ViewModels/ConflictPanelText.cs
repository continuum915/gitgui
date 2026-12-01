using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// What the conflict pane says when the editor can't show a file, and the
/// whole-file confirmation.
/// </summary>
public static class ConflictPanelText
{
    /// <summary>The line above today's panel, or null when there is nothing to explain.</summary>
    public static string? Reason(ConflictFileKind? kind) => kind switch
    {
        ConflictFileKind.NoMarkers => "No conflict markers left in this file. If it looks right, mark it resolved.",
        ConflictFileKind.OldGit => $"The built-in editor needs Git {GitConflictSupport.EditorMinimum.Major}.{GitConflictSupport.EditorMinimum.Minor} or later.",
        ConflictFileKind.Binary => "This file can't be edited here (it is a binary file).",
        ConflictFileKind.TooLarge => "This file can't be edited here (it is too large).",
        ConflictFileKind.Filtered => "This file can't be edited here (a filter such as Git LFS stores it).",
        ConflictFileKind.Encoding => "This file can't be edited here (its encoding is not UTF-8 or UTF-16).",
        ConflictFileKind.Symlink => "This file can't be edited here (it is a symbolic link).",
        ConflictFileKind.Submodule => "This file can't be edited here (it is a submodule).",
        _ => null
    };

    /// <summary>Files the editor can't show offer a whole side instead.</summary>
    public static bool CanTakeSide(ConflictFileKind? kind) =>
        kind is ConflictFileKind.Binary or ConflictFileKind.TooLarge or ConflictFileKind.Filtered or ConflictFileKind.Encoding
            or ConflictFileKind.Symlink or ConflictFileKind.Submodule;

    /// <summary>"Use your edits for src/x.png?" with the command it runs; the other side's changes to the file are lost.</summary>
    public static DialogViewModel TakeSideDialog(string path, ConflictSide side, ConflictLabels labels)
    {
        var (name, full, other) = side == ConflictSide.Ours ? (labels.Ours, labels.OursFull, labels.TheirsFull) : (labels.Theirs, labels.TheirsFull, labels.OursFull);
        var flag = side == ConflictSide.Ours ? "--ours" : "--theirs";
        return DialogViewModel.Destructive(
            $"Use {name} for {path}?",
            $"The file becomes the version from {full} and is marked resolved. The changes to it from {other} are left out.",
            $"git checkout {flag} -- {path} && git add -- {path}",
            $"Use {name}");
    }
}

/// <summary>The conflict pane's wording for one file and read: header name and folder, the fallback reason and side labels.</summary>
public sealed record ConflictPanel(string Path, ConflictFileKind? Kind, ConflictLabels Labels)
{
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];

    /// <summary>"src/Ledger/" for the dimmed folder before the name; empty at the root.</summary>
    public string Folder => Path[..(Path.LastIndexOf('/') + 1)];

    public string? FallbackReason => ConflictPanelText.Reason(Kind);

    public bool HasFallbackReason => FallbackReason is not null;

    public bool CanTakeSide => ConflictPanelText.CanTakeSide(Kind);

    public string TakeOursLabel => $"Use {Labels.Ours}";

    public string TakeTheirsLabel => $"Use {Labels.Theirs}";

    public string TakeOursTip => $"Make the whole file the version from {Labels.OursFull} and mark it resolved";

    public string TakeTheirsTip => $"Make the whole file the version from {Labels.TheirsFull} and mark it resolved";

    public string TakeOursName => $"Use {Labels.Ours} for the whole file";

    public string TakeTheirsName => $"Use {Labels.Theirs} for the whole file";

    /// <summary>"Use your edits in every conflict in this file": fills the open regions of this file only.</summary>
    public string UseOursForAllLabel => $"Use {Labels.Ours} in every conflict in this file";

    public string UseTheirsForAllLabel => $"Use {Labels.Theirs} in every conflict in this file";
}
