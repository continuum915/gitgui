using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Domain.App;

namespace GitGui.App.ViewModels;

/// <summary>
/// The conflict editor's Side by side / Inline markers switch and Show base. One setting
/// for every conflicted file, applied at once and saved in the background; loaded with the other preferences at startup.
/// </summary>
public sealed class ConflictLayoutViewModel : ViewModelBase
{
    private readonly IRepositoryPreferencesService _preferences;
    private readonly OperationStateViewModel _state;
    private readonly SemaphoreSlim _saving = new(1, 1);
    private ConflictLayout _layout = ConflictLayout.Default;

    public ConflictLayoutViewModel(IRepositoryPreferencesService preferences, OperationStateViewModel state)
    {
        _preferences = preferences;
        _state = state;
        ShowSideBySideCommand = new AsyncActionCommand(_ => Choose(_layout with { Inline = false }), state.Report);
        ShowInlineCommand = new AsyncActionCommand(_ => Choose(_layout with { Inline = true }), state.Report);
        ToggleBaseCommand = new AsyncActionCommand(_ => Choose(_layout with { ShowBase = !_layout.ShowBase }), state.Report);
    }

    /// <summary>Raised when either choice changes, so every region card can follow.</summary>
    public event EventHandler? Changed;

    public AsyncActionCommand ShowSideBySideCommand { get; }

    public AsyncActionCommand ShowInlineCommand { get; }

    public AsyncActionCommand ToggleBaseCommand { get; }

    public bool IsInline => _layout.Inline;

    public bool IsSideBySide => !_layout.Inline;

    public bool ShowBase => _layout.ShowBase;

    /// <summary>Takes the saved layout without saving it again.</summary>
    public void Apply(ConflictLayout layout) => Set(layout);

    // The toggles flip themselves when clicked; re-raising puts them back in step even when nothing changed.
    private Task Choose(ConflictLayout layout)
    {
        if (Set(layout))
        {
            return SaveAsync();
        }

        RaiseAll();
        return Task.CompletedTask;
    }

    private bool Set(ConflictLayout layout)
    {
        if (_layout == layout)
        {
            return false;
        }

        _layout = layout;
        RaiseAll();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void RaiseAll()
    {
        Raise(nameof(IsInline));
        Raise(nameof(IsSideBySide));
        Raise(nameof(ShowBase));
    }

    private async Task SaveAsync()
    {
        await _saving.WaitAsync();
        try
        {
            var saved = await _preferences.SetConflictLayoutAsync(_layout);
            if (saved.Warning is not null)
            {
                _state.Show(OperationOutcome.Succeeded("Save conflict view", "Conflict view changed.").WithWarnings([saved.Warning]));
            }
        }
        finally
        {
            _saving.Release();
        }
    }

    protected override void OnDisposed() => _saving.Dispose();
}
