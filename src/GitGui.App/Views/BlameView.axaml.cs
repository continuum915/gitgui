using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using GitGui.App.ViewModels;

namespace GitGui.App.Views;

/// <summary>View plumbing for blame: the shared hover highlight, scrolling to Blame the parent's line, and the clipboard.</summary>
public partial class BlameView : UserControl
{
    private BlameViewModel? _blame;

    public BlameView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as BlameViewModel);
        BlameRows.KeyDown += OpenMenuFromKeyboard;
    }

    private void Attach(BlameViewModel? blame)
    {
        if (_blame is not null)
        {
            _blame.PropertyChanged -= OnBlameChanged;
            _blame.Actions.CopyRequested -= OnCopyRequested;
        }

        _blame = blame;
        if (blame is not null)
        {
            blame.PropertyChanged += OnBlameChanged;
            blame.Actions.CopyRequested += OnCopyRequested;
        }
    }

    private void OnBlameChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BlameViewModel.ScrollTarget) && _blame?.ScrollTarget is { } target)
        {
            BlameRows.ScrollIntoView(target);
        }
        else if (e.PropertyName == nameof(BlameViewModel.Rows))
        {
            Scroller.Offset = default;
        }
    }

    private async void OnCopyRequested(object? sender, string hash)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            try
            {
                await clipboard.SetTextAsync(hash);
            }
            catch (Exception)
            {
                // A busy or missing clipboard is not worth an error.
            }
        }
    }

    // Shift+F10 or the Menu key on a run's hash opens the run's menu, as a right-click does.
    private static void OpenMenuFromKeyboard(object? sender, KeyEventArgs e)
    {
        var asked = e.Key == Key.Apps || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift);
        if (asked && e.Source is Control { Parent: Control { Parent: Border { ContextMenu: { } menu } gutter } })
        {
            menu.Open(gutter);
            e.Handled = true;
        }
    }

    private void Gutter_OnPointerEntered(object? sender, PointerEventArgs e) =>
        _blame?.Highlight((sender as Control)?.DataContext is BlameRowViewModel row ? row.Commit.Id : null);

    private void Gutter_OnPointerExited(object? sender, PointerEventArgs e) => _blame?.Highlight(null);
}
