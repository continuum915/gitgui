using GitGui.Application.Changes;

namespace GitGui.App.ViewModels;

/// <summary>
/// Main-pane content for a file with an unresolved conflict: guidance for the external merge tool, then Mark resolved
/// (or Keep / Delete when one side deleted the file), with the file's diff below. The built-in merge editor
/// will take this type over.
/// </summary>
public sealed class ConflictedFileViewModel
{
    public ConflictedFileViewModel(ChangeEntryViewModel entry, DiffViewModel diff, ConflictActionsViewModel actions)
    {
        Path = entry.Path;
        Deletion = ConflictWorkflow.Deletion(entry.File);
        Diff = diff;
        Actions = actions;
    }

    public string Path { get; }

    public ConflictDeletion Deletion { get; }

    public DiffViewModel Diff { get; }

    public ConflictActionsViewModel Actions { get; }

    /// <summary>One side deleted the file: the choice is Keep or Delete instead of Mark resolved.</summary>
    public bool IsDeleteConflict => Deletion != ConflictDeletion.None;

    public bool CanMarkResolved => !IsDeleteConflict;

    /// <summary>Both sides deleted it, so there is nothing to keep.</summary>
    public bool CanKeep => Deletion is ConflictDeletion.ByUs or ConflictDeletion.ByThem;

    public string Heading => $"{Path} has an unresolved conflict";

    public string Guidance => Deletion switch
    {
        ConflictDeletion.ByThem => "The other side deleted this file, and your side changed it. Keep your version, or delete it.",
        ConflictDeletion.ByUs => "Your side deleted this file, and the other side changed it. Keep their version, or delete it.",
        ConflictDeletion.Both => "Both sides deleted this file under different histories. Delete it to settle the conflict.",
        _ => "Open it in your merge tool (for example \"git mergetool\"), resolve the conflict and save. Then mark it resolved."
    };
}
