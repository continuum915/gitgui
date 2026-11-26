using Avalonia.Controls;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;

namespace GitGui.App.Views;

/// <summary>View plumbing only: F8 / Shift+F8 scroll the requested region card into view and focus its first quick pick.</summary>
public partial class ConflictEditorView : UserControl
{
    private ConflictEditorViewModel? _editor;

    public ConflictEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_editor is not null)
            {
                _editor.FocusRequested -= OnFocusRequested;
            }

            _editor = DataContext as ConflictEditorViewModel;
            if (_editor is not null)
            {
                _editor.FocusRequested += OnFocusRequested;
            }
        };
    }

    private void OnFocusRequested(object? sender, ConflictRegionViewModel region)
    {
        if (Regions.ContainerFromItem(region) is not { } card)
        {
            return;
        }

        card.BringIntoView();
        card.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.IsEffectivelyVisible)?.Focus();
    }
}
