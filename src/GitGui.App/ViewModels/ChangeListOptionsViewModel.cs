using GitGui.App.Commands;

namespace GitGui.App.ViewModels;

/// <summary>
/// How the Changes pane lists files: the typed filter, the flat list or folder tree, and which tree folders are
/// collapsed. Kept for the session only.
/// </summary>
public sealed class ChangeListOptionsViewModel : ViewModelBase
{
    private readonly HashSet<(ChangeSection, string)> _collapsed = [];
    private string _filterText = string.Empty;
    private ChangeFilter _filter = ChangeFilter.Parse(null);
    private bool _isTree;

    public ChangeListOptionsViewModel(Action<Exception> report)
    {
        ToggleTreeCommand = Sync(_ => IsTree = !IsTree, report);
        ClearFilterCommand = Sync(_ => FilterText = string.Empty, report);
        ToggleFolderCommand = Sync(folder => Expand(folder as ChangeFolderViewModel, (folder as ChangeFolderViewModel)?.IsExpanded == false), report);
        CollapseCommand = Sync(folder => Expand(folder as ChangeFolderViewModel, false), report);
        ExpandCommand = Sync(folder => Expand(folder as ChangeFolderViewModel, true), report);
    }

    /// <summary>Raised when the shown rows change: the filter, the view, or a folder opened or closed.</summary>
    public event EventHandler? Changed;

    public string FilterText
    {
        get => _filterText;
        set
        {
            if (SetField(ref _filterText, value ?? string.Empty))
            {
                _filter = ChangeFilter.Parse(_filterText);
                Raise(nameof(IsFiltering));
                Raise(nameof(IsFilterTyped));
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public ChangeFilter Filter => _filter;

    public bool IsFiltering => !_filter.IsEmpty;

    /// <summary>The box has text (even only spaces): its clear button shows.</summary>
    public bool IsFilterTyped => _filterText.Length > 0;

    /// <summary>Files are grouped by folder.</summary>
    public bool IsTree
    {
        get => _isTree;
        set
        {
            if (SetField(ref _isTree, value))
            {
                Raise(nameof(ViewTooltip));
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public string ViewTooltip => _isTree ? "Show as a list" : "Group by folder";

    public AsyncActionCommand ToggleTreeCommand { get; }

    public AsyncActionCommand ClearFilterCommand { get; }

    /// <summary>A folder row's arrow; the parameter is the folder.</summary>
    public AsyncActionCommand ToggleFolderCommand { get; }

    /// <summary>Left arrow on a folder row; the parameter is the folder (nothing happens for none).</summary>
    public AsyncActionCommand CollapseCommand { get; }

    /// <summary>Right arrow on a folder row; the parameter is the folder (nothing happens for none).</summary>
    public AsyncActionCommand ExpandCommand { get; }

    public bool IsCollapsed(ChangeSection section, string path) => _collapsed.Contains((section, path));

    private void Expand(ChangeFolderViewModel? folder, bool expand)
    {
        if (folder is not null && (expand ? _collapsed.Remove((folder.Section, folder.Path)) : _collapsed.Add((folder.Section, folder.Path))))
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static AsyncActionCommand Sync(Action<object?> action, Action<Exception> report) =>
        new(parameter =>
        {
            action(parameter);
            return Task.CompletedTask;
        }, report);
}
