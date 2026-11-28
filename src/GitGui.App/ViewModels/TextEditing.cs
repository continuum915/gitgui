namespace GitGui.App.ViewModels;

/// <summary>The Edit menu's clipboard and undo actions.</summary>
public enum TextEdit
{
    Undo,
    Redo,
    Cut,
    Copy,
    Paste,
    SelectAll
}

/// <summary>
/// The text box the Edit menu acts on: the one that had focus before the menu opened. The view supplies it, since only
/// the view knows about focus; with none, the Edit menu's text actions are disabled.
/// </summary>
public interface ITextEditor
{
    bool CanRun(TextEdit edit);

    void Run(TextEdit edit);
}
