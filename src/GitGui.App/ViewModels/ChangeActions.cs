namespace GitGui.App.ViewModels;

/// <summary>
/// The focused view models the Changes pane hosts besides its lists: discarding, the operation bar (whose conflicts the
/// pane lists), resolving a conflicted file, the built-in conflict editor, and the filter and list/tree view.
/// </summary>
public sealed record ChangeActions(DiscardViewModel Discard, OperationBarViewModel Operation, ConflictActionsViewModel Conflicts, ConflictEditorHost Editor, ChangeListOptionsViewModel List);
