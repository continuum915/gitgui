using System.ComponentModel;

namespace GitGui.App.ViewModels;

/// <summary>
/// A stash chosen in the sidebar taking over the main pane without moving the middle pane. While it is shown its files drive
/// the diff; <c>shown</c> tells the workspace when it appears (deselect the mode's own item) or goes (give the diff back).
/// </summary>
public sealed class WorkspaceStash(DiffViewModel diff, Action<bool> shown) : IDisposable
{
    private StashDetailsViewModel? _stash;

    /// <summary>The main pane content for the stash, once the sidebar's stash list is attached.</summary>
    public StashDetailContent? Content { get; private set; }

    public bool IsShown => _stash?.HasStash == true;

    public void Attach(StashDetailsViewModel stash)
    {
        _stash = stash;
        Content = new StashDetailContent(stash, diff);
        stash.PropertyChanged += OnStashChanged;
        stash.FileSelected += OnStashFileSelected;
    }

    public void Clear() => _stash?.Clear();

    private void OnStashChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StashDetailsViewModel.Stash))
        {
            if (IsShown)
            {
                diff.ShowStashFile(_stash!.Current);
            }

            shown(IsShown);
        }
    }

    private void OnStashFileSelected(object? sender, StashFileSelection? selection)
    {
        if (IsShown)
        {
            diff.ShowStashFile(selection);
        }
    }

    public void Dispose()
    {
        if (_stash is not null)
        {
            _stash.PropertyChanged -= OnStashChanged;
            _stash.FileSelected -= OnStashFileSelected;
        }
    }
}
