using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Domain.App;

namespace GitGui.App.ViewModels;

/// <summary>
/// The File tab's Diff | Blame toggle (Alt+B) and blame's Ignore whitespace. Kept from row
/// to row and saved in the background; loaded with the other preferences at startup (see <see cref="Apply"/>).
/// </summary>
public sealed class FileViewOptionsViewModel : ViewModelBase
{
    private readonly IRepositoryPreferencesService _preferences;
    private readonly OperationStateViewModel _state;
    private readonly SemaphoreSlim _saving = new(1, 1);
    private FileHistoryOptions _options = FileHistoryOptions.Default;

    public FileViewOptionsViewModel(IRepositoryPreferencesService preferences, OperationStateViewModel state)
    {
        _preferences = preferences;
        _state = state;
        ShowDiffCommand = new AsyncActionCommand(_ => SetViewAsync(FileHistoryView.Diff), state.Report);
        ShowBlameCommand = new AsyncActionCommand(_ => SetViewAsync(FileHistoryView.Blame), state.Report);
        ToggleCommand = new AsyncActionCommand(_ => SetViewAsync(IsBlame ? FileHistoryView.Diff : FileHistoryView.Blame), state.Report);
        ToggleWhitespaceCommand = new AsyncActionCommand(_ => ChooseAsync(_options with { IgnoreWhitespace = !_options.IgnoreWhitespace }), state.Report);
    }

    public AsyncActionCommand ShowDiffCommand { get; }

    public AsyncActionCommand ShowBlameCommand { get; }

    /// <summary>Alt+B: Diff ↔ Blame.</summary>
    public AsyncActionCommand ToggleCommand { get; }

    public AsyncActionCommand ToggleWhitespaceCommand { get; }

    public FileHistoryView View => _options.View;

    public bool IsBlame => _options.View == FileHistoryView.Blame;

    public bool IsDiff => !IsBlame;

    public bool IgnoreWhitespace => _options.IgnoreWhitespace;

    /// <summary>Takes the saved choices without saving them again.</summary>
    public void Apply(FileHistoryOptions options) =>
        Set(Enum.IsDefined(options.View) ? options : options with { View = FileHistoryView.Diff });

    public Task SetViewAsync(FileHistoryView view) => ChooseAsync(_options with { View = view });

    // The toggle buttons check themselves when clicked; re-raising puts them back in step even when nothing changed.
    private Task ChooseAsync(FileHistoryOptions options)
    {
        if (Set(options))
        {
            return SaveAsync();
        }

        Raise(nameof(IsBlame));
        Raise(nameof(IsDiff));
        Raise(nameof(IgnoreWhitespace));
        return Task.CompletedTask;
    }

    private bool Set(FileHistoryOptions options)
    {
        var old = _options;
        if (old == options)
        {
            return false;
        }

        _options = options;
        foreach (var name in new[] { nameof(View), nameof(IsBlame), nameof(IsDiff), nameof(IgnoreWhitespace) })
        {
            Raise(name);
        }

        return true;
    }

    private async Task SaveAsync()
    {
        await _saving.WaitAsync();
        try
        {
            var saved = await _preferences.SetFileHistoryOptionsAsync(_options);
            if (saved.Warning is not null)
            {
                _state.Show(OperationOutcome.Succeeded("Save file history view", "File history view changed.").WithWarnings([saved.Warning]));
            }
        }
        finally
        {
            _saving.Release();
        }
    }

    protected override void OnDisposed() => _saving.Dispose();
}
