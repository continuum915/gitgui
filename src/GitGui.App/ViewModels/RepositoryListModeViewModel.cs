using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Domain.App;

namespace GitGui.App.ViewModels;

/// <summary>
/// How the repository list shows: expanded, as a rail of initials, or hidden (Ctrl+Shift+B toggles hidden and expanded, the
/// header's button collapses to the rail). Remembered between runs.
/// </summary>
public sealed class RepositoryListModeViewModel : ViewModelBase
{
    private readonly IRepositoryPreferencesService _preferences;
    private readonly OperationStateViewModel _state;
    private readonly SemaphoreSlim _saving = new(1, 1);
    private RepositoryListMode _mode = RepositoryListMode.Expanded;

    public RepositoryListModeViewModel(IRepositoryPreferencesService preferences, OperationStateViewModel state)
    {
        _preferences = preferences;
        _state = state;
        ToggleCommand = new AsyncActionCommand(_ => SetAsync(_mode == RepositoryListMode.Hidden ? RepositoryListMode.Expanded : RepositoryListMode.Hidden), state.Report);
        CollapseCommand = new AsyncActionCommand(_ => SetAsync(RepositoryListMode.Rail), state.Report);
        ExpandCommand = new AsyncActionCommand(_ => SetAsync(RepositoryListMode.Expanded), state.Report);
    }

    public RepositoryListMode Mode
    {
        get => _mode;
        private set
        {
            if (SetField(ref _mode, value))
            {
                Raise(nameof(IsExpanded));
                Raise(nameof(IsRail));
                Raise(nameof(IsShown));
            }
        }
    }

    public bool IsExpanded => _mode == RepositoryListMode.Expanded;

    public bool IsRail => _mode == RepositoryListMode.Rail;

    public bool IsShown => _mode != RepositoryListMode.Hidden;

    /// <summary>Ctrl+Shift+B: hides the list, or shows it expanded.</summary>
    public AsyncActionCommand ToggleCommand { get; }

    /// <summary>The header's collapse button: a rail of initials.</summary>
    public AsyncActionCommand CollapseCommand { get; }

    /// <summary>The rail's expand button.</summary>
    public AsyncActionCommand ExpandCommand { get; }

    /// <summary>Takes the saved mode at startup without saving it again (settings are normalized when read).</summary>
    public void Apply(RepositoryListMode mode) => Mode = mode;

    /// <summary>Shows the list in <paramref name="mode"/> and saves that; one save at a time, always of the latest mode.</summary>
    public async Task SetAsync(RepositoryListMode mode)
    {
        Mode = mode;
        await _saving.WaitAsync();
        try
        {
            var latest = _mode;
            var saved = await _preferences.UpdateSettingsAsync(settings => settings with { RepositoryList = latest });
            if (saved.Warning is not null)
            {
                _state.Show(OperationOutcome.Succeeded("Save repository list", "Repository list changed.").WithWarnings([saved.Warning]));
            }
        }
        finally
        {
            _saving.Release();
        }
    }

    protected override void OnDisposed() => _saving.Dispose();
}
