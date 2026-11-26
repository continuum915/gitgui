using GitGui.Application.Operations;
using GitGui.Application.Preferences;

namespace GitGui.App.ViewModels;

/// <summary>
/// The command palette's recently used commands: the last <see cref="Limit"/> distinct commands
/// run from the palette, newest first, saved with the other preferences.
/// </summary>
public sealed class PaletteRecentsViewModel : ViewModelBase
{
    public const int Limit = 5;

    private readonly IRepositoryPreferencesService _preferences;
    private readonly OperationStateViewModel _state;
    private readonly SemaphoreSlim _saving = new(1, 1);
    private IReadOnlyList<string> _keys = [];

    public PaletteRecentsViewModel(IRepositoryPreferencesService preferences, OperationStateViewModel state)
    {
        _preferences = preferences;
        _state = state;
    }

    /// <summary>Command keys (their palette labels), newest first.</summary>
    public IReadOnlyList<string> Keys => _keys;

    /// <summary>Takes the saved list at startup.</summary>
    public void Apply(IReadOnlyList<string>? saved) => _keys = Normalize(saved ?? []);

    /// <summary>Moves <paramref name="key"/> to the front and saves in the background.</summary>
    public void Record(string key)
    {
        _keys = Normalize(_keys.Prepend(key));
        _ = SaveAsync();
    }

    private static IReadOnlyList<string> Normalize(IEnumerable<string> keys) =>
        keys.Where(key => !string.IsNullOrWhiteSpace(key)).Distinct(StringComparer.Ordinal).Take(Limit).ToArray();

    private async Task SaveAsync()
    {
        try
        {
            // One save at a time, always of the latest list.
            await _saving.WaitAsync();
            try
            {
                var saved = await _preferences.SetRecentCommandsAsync(_keys);
                if (saved.Warning is not null)
                {
                    _state.Show(OperationOutcome.Succeeded("Save recent commands", "Command run.").WithWarnings([saved.Warning]));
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
