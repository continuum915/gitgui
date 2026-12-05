using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Domain.App;

namespace GitGui.App.ViewModels;

/// <summary>
/// The Unified/Split switch. One setting shared by every diff (Changes, History, later Compare), applied at once
/// and saved in the background. It is loaded with the other preferences at startup (see <see cref="Apply"/>).
/// </summary>
public sealed class DiffLayoutViewModel : ViewModelBase
{
    private readonly IRepositoryPreferencesService _preferences;
    private readonly OperationStateViewModel _state;
    private readonly SemaphoreSlim _saving = new(1, 1);
    private DiffLayout _layout;

    public DiffLayoutViewModel(IRepositoryPreferencesService preferences, OperationStateViewModel state)
    {
        _preferences = preferences;
        _state = state;
        ShowUnifiedCommand = new AsyncActionCommand(_ => Choose(DiffLayout.Unified), state.Report);
        ShowSplitCommand = new AsyncActionCommand(_ => Choose(DiffLayout.Split), state.Report);
    }

    public AsyncActionCommand ShowUnifiedCommand { get; }

    public AsyncActionCommand ShowSplitCommand { get; }

    public DiffLayout Layout => _layout;

    public bool IsSplit => _layout == DiffLayout.Split;

    public bool IsUnified => !IsSplit;

    /// <summary>Takes the saved layout without saving it again.</summary>
    public void Apply(DiffLayout layout) => Set(Enum.IsDefined(layout) ? layout : DiffLayout.Unified);

    // The switch's buttons toggle themselves when clicked; re-raising puts them back in step even when nothing changed.
    private Task Choose(DiffLayout layout)
    {
        if (Set(layout))
        {
            return SaveAsync();
        }

        Raise(nameof(IsSplit));
        Raise(nameof(IsUnified));
        return Task.CompletedTask;
    }

    private bool Set(DiffLayout layout)
    {
        if (!SetField(ref _layout, layout, nameof(Layout)))
        {
            return false;
        }

        Raise(nameof(IsSplit));
        Raise(nameof(IsUnified));
        return true;
    }

    // One save at a time, always of the latest choice, so a quick change of mind can't be overwritten by an older write.
    private async Task SaveAsync()
    {
        await _saving.WaitAsync();
        try
        {
            var layout = _layout;
            var saved = await _preferences.UpdateSettingsAsync(settings => settings with { DiffLayout = layout });
            if (saved.Warning is not null)
            {
                _state.Show(OperationOutcome.Succeeded("Save diff layout", "Diff layout changed.").WithWarnings([saved.Warning]));
            }
        }
        finally
        {
            _saving.Release();
        }
    }

    protected override void OnDisposed() => _saving.Dispose();
}
