namespace GitGui.App.ViewModels;

/// <summary>
/// The focused view models the Changes pane hosts besides its lists: discarding, the operation bar (whose conflicts the
/// pane lists), resolving a conflicted file, and the built-in conflict editor.
/// </summary>
public sealed record ChangeActions(DiscardViewModel Discard, OperationBarViewModel Operation, ConflictActionsViewModel Conflicts, ConflictEditorHost Editor);
