using Avalonia.Styling;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Domain.App;

namespace GitGui.App.ViewModels;

/// <summary>The System / Dark / Light setting: loaded from preferences, applied by the window, saved on change.</summary>
public sealed class ThemeViewModel : ViewModelBase
{
    private readonly IRepositoryPreferencesService _preferences;
    private readonly OperationStateViewModel _state;
    private readonly SemaphoreSlim _saving = new(1, 1);
    private ThemePreference _preference;
    private bool _loaded;

    public ThemeViewModel(IRepositoryPreferencesService preferences, OperationStateViewModel state)
    {
        _preferences = preferences;
        _state = state;
    }

    public IReadOnlyList<ThemePreference> Choices { get; } = Enum.GetValues<ThemePreference>();

    /// <summary>The user's choice. Setting it applies at once and saves in the background.</summary>
    public ThemePreference Preference
    {
        get => _preference;
        set
        {
            if (SetField(ref _preference, value))
            {
                Raise(nameof(Variant));
                if (_loaded)
                {
                    _ = SaveAsync();
                }
            }
        }
    }

    /// <summary>What the application should request: Default follows the operating system.</summary>
    public ThemeVariant Variant => _preference switch
    {
        ThemePreference.Dark => ThemeVariant.Dark,
        ThemePreference.Light => ThemeVariant.Light,
        _ => ThemeVariant.Default
    };

    /// <summary>Reads the saved choice. Run before the repository starts so the two preference reads never overlap a save.</summary>
    public async Task<PreferencesResult> LoadAsync()
    {
        var loaded = await _preferences.LoadAsync();
        Preference = loaded.Settings.Theme;
        _loaded = true;
        return loaded;
    }

    private async Task SaveAsync()
    {
        try
        {
            // One save at a time, always of the latest choice, so a quick change of mind can't be overwritten by an older write.
            await _saving.WaitAsync();
            try
            {
                var preference = _preference;
                var saved = await _preferences.UpdateSettingsAsync(settings => settings with { Theme = preference });
                if (saved.Warning is not null)
                {
                    _state.Show(OperationOutcome.Succeeded("Save theme", "Theme changed.").WithWarnings([saved.Warning]));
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
