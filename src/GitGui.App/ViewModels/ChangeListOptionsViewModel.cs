using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Domain.App;

namespace GitGui.App.ViewModels;

/// <summary>
/// How the Changes pane lists files: the typed filter, the flat list or folder tree, and which tree folders are
/// collapsed. The list or tree choice is saved (Settings → Changes); the filter and collapsed folders are kept for the session.
/// </summary>
public sealed class ChangeListOptionsViewModel : ViewModelBase
{
    private readonly IRepositoryPreferencesService _preferences;
    private readonly OperationStateViewModel _state;
    private readonly SemaphoreSlim _saving = new(1, 1);
    private readonly HashSet<(ChangeSection, string)> _collapsed = [];
    private string _filterText = string.Empty;
    private ChangeFilter _filter = ChangeFilter.Parse(null);
    private bool _isTree;

    public ChangeListOptionsViewModel(IRepositoryPreferencesService preferences, OperationStateViewModel state)
    {
        _preferences = preferences;
        _state = state;
        Action<Exception> report = state.Report;
        ToggleTreeCommand = Sync(_ => Choose(!IsTree), report);
        ShowListCommand = Sync(_ => Choose(false), report);
        ShowTreeCommand = Sync(_ => Choose(true), report);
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

    /// <summary>Files are grouped by folder. Setting it applies at once and saves in the background.</summary>
    public bool IsTree
    {
        get => _isTree;
        set => Choose(value);
    }

    /// <summary>Files are one flat list.</summary>
    public bool IsList => !_isTree;

    public string ViewTooltip => _isTree ? "Show as a list" : "Group by folder";

    public AsyncActionCommand ToggleTreeCommand { get; }

    /// <summary>Settings → Changes → List.</summary>
    public AsyncActionCommand ShowListCommand { get; }

    /// <summary>Settings → Changes → Tree.</summary>
    public AsyncActionCommand ShowTreeCommand { get; }

    /// <summary>Takes the saved choice without saving it again.</summary>
    public void Apply(ChangeListLayout layout) => Set(layout == ChangeListLayout.Tree);

    public AsyncActionCommand ClearFilterCommand { get; }

    /// <summary>A folder row's arrow; the parameter is the folder.</summary>
    public AsyncActionCommand ToggleFolderCommand { get; }

    /// <summary>Left arrow on a folder row; the parameter is the folder (nothing happens for none).</summary>
    public AsyncActionCommand CollapseCommand { get; }

    /// <summary>Right arrow on a folder row; the parameter is the folder (nothing happens for none).</summary>
    public AsyncActionCommand ExpandCommand { get; }

    // The Settings buttons toggle themselves when clicked; re-raising puts them back in step even when nothing changed.
    private void Choose(bool tree)
    {
        if (Set(tree))
        {
            _ = SaveAsync();
            return;
        }

        Raise(nameof(IsTree));
        Raise(nameof(IsList));
    }

    private bool Set(bool tree)
    {
        if (!SetField(ref _isTree, tree, nameof(IsTree)))
        {
            return false;
        }

        Raise(nameof(IsList));
        Raise(nameof(ViewTooltip));
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    // One save at a time, always of the latest choice, so a quick change of mind can't be overwritten by an older write.
    private async Task SaveAsync()
    {
        try
        {
            await _saving.WaitAsync();
            try
            {
                var layout = _isTree ? ChangeListLayout.Tree : ChangeListLayout.List;
                var saved = await _preferences.UpdateSettingsAsync(settings => settings with { ChangeList = layout });
                if (saved.Warning is not null)
                {
                    _state.Show(OperationOutcome.Succeeded("Save Changes view", "Changes view changed.").WithWarnings([saved.Warning]));
                }
            }
            finally
            {
                _saving.Release();
            }
        }
        catch (Exception exception)
        {
            _state.Report(exception);
        }
    }

    public bool IsCollapsed(ChangeSection section, string path) => _collapsed.Contains((section, path));

    private void Expand(ChangeFolderViewModel? folder, bool expand)
    {
        if (folder is not null && (expand ? _collapsed.Remove((folder.Section, folder.Path)) : _collapsed.Add((folder.Section, folder.Path))))
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnDisposed() => _saving.Dispose();

    private static AsyncActionCommand Sync(Action<object?> action, Action<Exception> report) =>
        new(parameter =>
        {
            action(parameter);
            return Task.CompletedTask;
        }, report);
}
