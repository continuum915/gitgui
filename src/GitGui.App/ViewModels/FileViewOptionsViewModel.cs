using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Domain.App;

namespace GitGui.App.ViewModels;

/// <summary>
/// The File tab's Diff | Blame toggle (Alt+B), kept from row to row and saved in the background; loaded with the other
/// preferences at startup (see <see cref="Apply"/>). Blame's Ignore whitespace is the shared Settings → Diffs option.
/// </summary>
public sealed class FileViewOptionsViewModel : ViewModelBase
{
    private readonly IRepositoryPreferencesService _preferences;
    private readonly OperationStateViewModel _state;
    private readonly SemaphoreSlim _saving = new(1, 1);
    private FileHistoryOptions _options = FileHistoryOptions.Default;

    public FileViewOptionsViewModel(IRepositoryPreferencesService preferences, OperationStateViewModel state, DiffWhitespaceViewModel whitespace)
    {
        _preferences = preferences;
        _state = state;
        Whitespace = whitespace;
        Whitespace.PropertyChanged += OnWhitespaceChanged;
        ShowDiffCommand = new AsyncActionCommand(_ => SetViewAsync(FileHistoryView.Diff), state.Report);
        ShowBlameCommand = new AsyncActionCommand(_ => SetViewAsync(FileHistoryView.Blame), state.Report);
        ToggleCommand = new AsyncActionCommand(_ => SetViewAsync(IsBlame ? FileHistoryView.Diff : FileHistoryView.Blame), state.Report);
    }

    /// <summary>Ignore whitespace, shared with every diff (Settings → Diffs).</summary>
    public DiffWhitespaceViewModel Whitespace { get; }

    public AsyncActionCommand ShowDiffCommand { get; }

    public AsyncActionCommand ShowBlameCommand { get; }

    /// <summary>Alt+B: Diff ↔ Blame.</summary>
    public AsyncActionCommand ToggleCommand { get; }

    public AsyncActionCommand ToggleWhitespaceCommand => Whitespace.ToggleCommand;

    public FileHistoryView View => _options.View;

    public bool IsBlame => _options.View == FileHistoryView.Blame;

    public bool IsDiff => !IsBlame;

    public bool IgnoreWhitespace => Whitespace.IgnoreWhitespace;

    /// <summary>Takes the saved Diff or Blame choice without saving it again (its legacy Ignore whitespace is not used).</summary>
    public void Apply(FileHistoryOptions options) =>
        Set(new FileHistoryOptions(Enum.IsDefined(options.View) ? options.View : FileHistoryView.Diff, false));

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
        foreach (var name in new[] { nameof(View), nameof(IsBlame), nameof(IsDiff) })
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

    private void OnWhitespaceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiffWhitespaceViewModel.IgnoreWhitespace))
        {
            Raise(nameof(IgnoreWhitespace));
        }
    }

    protected override void OnDisposed()
    {
        Whitespace.PropertyChanged -= OnWhitespaceChanged;
        _saving.Dispose();
    }
}
