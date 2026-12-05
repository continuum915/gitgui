using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Application.Sessions;
using GitGui.Domain.App;

namespace GitGui.App.ViewModels;

/// <summary>One choice in Settings → General → Open in Terminal uses: greyed out, with the reason, when it isn't installed.</summary>
public sealed record TerminalOption(TerminalChoice Choice, string? Unavailable)
{
    public string Label => Choice.Label();

    public bool IsAvailable => Unavailable is null;

    /// <summary>The tooltip: why it can't be chosen, or nothing.</summary>
    public string? Reason => Unavailable is null ? null : $"Not available: {Unavailable}.";

    public override string ToString() => Label;
}

/// <summary>
/// Which terminal Open in Terminal starts: loaded from settings at startup, chosen in Settings → General, saved on change.
/// Availability is checked again each time Settings opens (<see cref="Refresh"/>), so installing a terminal needs no restart.
/// </summary>
public sealed class TerminalChoiceViewModel : ViewModelBase
{
    private readonly IRepositoryPreferencesService _preferences;
    private readonly OperationStateViewModel _state;
    private readonly IRepositoryFolderWorkflow _folder;
    private readonly SemaphoreSlim _saving = new(1, 1);
    private IReadOnlyList<TerminalOption> _options;
    private TerminalChoice _choice;

    public TerminalChoiceViewModel(IRepositoryPreferencesService preferences, OperationStateViewModel state, IRepositoryFolderWorkflow folder)
    {
        _preferences = preferences;
        _state = state;
        _folder = folder;
        _options = Read();
    }

    /// <summary>Every terminal, in the order Settings lists them, with whether it can be used.</summary>
    public IReadOnlyList<TerminalOption> Options
    {
        get => _options;
        private set => SetField(ref _options, value);
    }

    /// <summary>The chosen terminal.</summary>
    public TerminalChoice Choice => _choice;

    /// <summary>The Settings combo box's selection. Choosing an unavailable one is ignored; choosing applies and saves.</summary>
    public TerminalOption? Selected
    {
        get => _options.FirstOrDefault(option => option.Choice == _choice);
        set
        {
            if (value is null || !value.IsAvailable || value.Choice == _choice)
            {
                Raise();
                return;
            }

            _choice = value.Choice;
            Raise();
            Raise(nameof(Choice));
            _ = SaveAsync();
        }
    }

    /// <summary>Takes the saved choice without saving it again.</summary>
    public void Apply(TerminalChoice choice)
    {
        _choice = Enum.IsDefined(choice) ? choice : TerminalChoice.AutoDetect;
        Raise(nameof(Selected));
        Raise(nameof(Choice));
    }

    /// <summary>Checks again which terminals are installed.</summary>
    public void Refresh()
    {
        Options = Read();
        Raise(nameof(Selected));
    }

    private IReadOnlyList<TerminalOption> Read() =>
        Enum.GetValues<TerminalChoice>().Select(choice => new TerminalOption(choice, _folder.TerminalUnavailable(choice))).ToArray();

    // One save at a time, always of the latest choice, so a quick change of mind can't be overwritten by an older write.
    private async Task SaveAsync()
    {
        try
        {
            await _saving.WaitAsync();
            try
            {
                var choice = _choice;
                var saved = await _preferences.UpdateSettingsAsync(settings => settings with { Terminal = choice });
                if (saved.Warning is not null)
                {
                    _state.Show(OperationOutcome.Succeeded("Save terminal", "Terminal changed.").WithWarnings([saved.Warning]));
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

    protected override void OnDisposed() => _saving.Dispose();
}
