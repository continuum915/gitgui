using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;

namespace GitGui.App.ViewModels;

/// <summary>
/// The sidebar column: clone header, worktrees, view switch, branches, remotes, tags and stashes. Its collapsed
/// state (Ctrl+B) is remembered between runs. The lists come from <see cref="Lists"/>; the repository bar and the
/// workspace own their own lifetimes. <see cref="Repositories"/> is the repository list to its left (Ctrl+Shift+B).
/// </summary>
public sealed class SidebarViewModel : ViewModelBase
{
    private readonly IRepositoryPreferencesService _preferences;
    private readonly OperationStateViewModel _state;
    private readonly SemaphoreSlim _saving = new(1, 1);
    private bool _isVisible = true;

    public SidebarViewModel(
        RepositoryBarViewModel repository,
        WorkspaceViewModel workspace,
        SidebarListsViewModel lists,
        IRepositoryPreferencesService preferences,
        OperationStateViewModel state)
    {
        Repository = repository;
        Workspace = workspace;
        Lists = lists;
        _preferences = preferences;
        _state = state;
        ToggleCommand = new AsyncActionCommand(_ => SetVisibleAsync(!_isVisible), state.Report);
    }

    public RepositoryBarViewModel Repository { get; }

    public WorkspaceViewModel Workspace { get; }

    public SidebarListsViewModel Lists { get; }

    /// <summary>The repository list at the window's left edge: groups, recent repositories and their worktrees.</summary>
    public RepositoryListViewModel Repositories => Lists.Repositories;

    /// <summary>The branch picker (for the "+" and the current-branch row).</summary>
    public BranchesViewModel Branches => Lists.Picker;

    public AsyncActionCommand ToggleCommand { get; }

    public bool IsVisible
    {
        get => _isVisible;
        private set
        {
            if (SetField(ref _isVisible, value))
            {
                Lists.IsActive = value;
            }
        }
    }

    /// <summary>Takes the saved state at startup without saving it again.</summary>
    public void Apply(bool hidden) => IsVisible = !hidden;

    private async Task SetVisibleAsync(bool visible)
    {
        IsVisible = visible;

        // One save at a time, always of the latest state.
        await _saving.WaitAsync();
        try
        {
            var saved = await _preferences.SetSidebarHiddenAsync(!_isVisible);
            if (saved.Warning is not null)
            {
                _state.Show(OperationOutcome.Succeeded("Save sidebar", "Sidebar toggled.").WithWarnings([saved.Warning]));
            }
        }
        finally
        {
            _saving.Release();
        }
    }

    protected override void OnDisposed()
    {
        _saving.Dispose();
        Lists.Dispose();
    }
}
