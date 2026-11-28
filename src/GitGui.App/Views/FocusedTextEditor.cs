using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using GitGui.App.ViewModels;

namespace GitGui.App.Views;

/// <summary>
/// The Edit menu's target: the text box that last had focus outside the menu. Opening the menu moves focus to it, so
/// the target is remembered on focus changes, not read when an Edit row runs. Focus going to anything else that is not
/// part of a menu clears it. After an edit, focus goes back to the text box.
/// </summary>
public sealed class FocusedTextEditor : ITextEditor
{
    private TextBox? _target;

    public FocusedTextEditor(Window window)
    {
        window.AddHandler(InputElement.GotFocusEvent, OnGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    public bool CanRun(TextEdit edit) => _target is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } box && edit switch
    {
        TextEdit.Undo => box.CanUndo,
        TextEdit.Redo => box.CanRedo,
        TextEdit.Cut => box.CanCut,
        TextEdit.Copy => box.CanCopy,
        TextEdit.Paste => box.CanPaste,
        TextEdit.SelectAll => !string.IsNullOrEmpty(box.Text),
        _ => false
    };

    public void Run(TextEdit edit)
    {
        if (_target is not { } box || !CanRun(edit))
        {
            return;
        }

        box.Focus();
        switch (edit)
        {
            case TextEdit.Undo: box.Undo(); break;
            case TextEdit.Redo: box.Redo(); break;
            case TextEdit.Cut: box.Cut(); break;
            case TextEdit.Copy: box.Copy(); break;
            case TextEdit.Paste: box.Paste(); break;
            case TextEdit.SelectAll: box.SelectAll(); break;
        }
    }

    private void OnGotFocus(object? sender, FocusChangedEventArgs e)
    {
        switch (e.Source)
        {
            case TextBox box:
                _target = box;
                break;
            case MenuItem or Menu:
                break;
            default:
                _target = null;
                break;
        }
    }
}
