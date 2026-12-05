using GitGui.App.Commands;
using GitGui.Application.Diff;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;

namespace GitGui.App.ViewModels;

/// <summary>
/// Settings → Diffs → Ignore whitespace, also the File tab's blame checkbox: one saved value. It sets the shared option the
/// diff services read, and <see cref="Changed"/> tells the open diff and blame to read again.
/// </summary>
public sealed class DiffWhitespaceViewModel : ViewModelBase
{
    private readonly IRepositoryPreferencesService _preferences;
    private readonly OperationStateViewModel _state;
    private readonly DiffWhitespace _shared;
    private readonly SemaphoreSlim _saving = new(1, 1);

    public DiffWhitespaceViewModel(IRepositoryPreferencesService preferences, OperationStateViewModel state, DiffWhitespace shared)
    {
        _preferences = preferences;
        _state = state;
        _shared = shared;
        ToggleCommand = new AsyncActionCommand(_ => ChooseAsync(!IgnoreWhitespace), state.Report);
    }

    /// <summary>Raised after the choice changes (not when the saved value is applied at startup).</summary>
    public event EventHandler? Changed;

    /// <summary>Diffs and blame leave out whitespace-only changes.</summary>
    public bool IgnoreWhitespace => _shared.Ignore;

    public AsyncActionCommand ToggleCommand { get; }

    /// <summary>Takes the saved choice without saving it again.</summary>
    public void Apply(bool ignore)
    {
        _shared.Ignore = ignore;
        Raise(nameof(IgnoreWhitespace));
    }

    // The check box toggles itself when clicked; re-raising keeps it in step with the saved value.
    private Task ChooseAsync(bool ignore)
    {
        if (ignore == _shared.Ignore)
        {
            Raise(nameof(IgnoreWhitespace));
            return Task.CompletedTask;
        }

        _shared.Ignore = ignore;
        Raise(nameof(IgnoreWhitespace));
        Changed?.Invoke(this, EventArgs.Empty);
        return SaveAsync();
    }

    // One save at a time, always of the latest choice, so a quick change of mind can't be overwritten by an older write.
    private async Task SaveAsync()
    {
        await _saving.WaitAsync();
        try
        {
            var ignore = _shared.Ignore;
            var saved = await _preferences.UpdateSettingsAsync(settings => settings with { IgnoreWhitespace = ignore });
            if (saved.Warning is not null)
            {
                _state.Show(OperationOutcome.Succeeded("Save Ignore whitespace", "Ignore whitespace changed.").WithWarnings([saved.Warning]));
            }
        }
        finally
        {
            _saving.Release();
        }
    }

    protected override void OnDisposed() => _saving.Dispose();
}
