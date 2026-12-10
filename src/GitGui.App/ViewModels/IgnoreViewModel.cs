using System.ComponentModel;
using GitGui.App.Commands;
using GitGui.Application.Changes;
using GitGui.Application.Preferences;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Ignore…" for the files selected in the Changes list: a dialog for what to ignore and where (the last place is
/// remembered), then the patterns are appended. Only untracked files can be ignored: Git keeps tracking a file it tracks.
/// </summary>
public sealed class IgnoreViewModel : ViewModelBase
{
    private readonly IIgnoreWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private readonly IRepositoryPreferencesService _preferences;
    private ChangeSelectionViewModel? _selection;
    private IgnoreDestination _destination = IgnoreDestination.Repository;

    public IgnoreViewModel(IIgnoreWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay, IRepositoryPreferencesService preferences)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        _preferences = preferences;
        RequestCommand = new AsyncActionCommand(_ => RequestAsync(), state.Report, _ => Hint is null);
        _state.IsBusyChanged += OnChanged;
        _sessions.SnapshotChanged += OnSnapshotChanged;
    }

    /// <summary>Opens the dialog for the files selected in the Changes list.</summary>
    public AsyncActionCommand RequestCommand { get; }

    /// <summary>Why Ignore is unavailable right now, or null.</summary>
    public string? Hint => RemoteAvailability.Reason(_sessions.Current, _state.IsBusy) ?? Refusal(_sessions.Current, Paths);

    public string Tooltip => Hint ?? "Stop Git from listing the selected files: add them to .gitignore or another ignore file";

    /// <summary>Where the dialog opens: the destination last written to (Settings are not involved).</summary>
    public IgnoreDestination Destination => _destination;

    private IReadOnlyList<string> Paths => _selection?.Paths(ChangeSection.Working) ?? [];

    /// <summary>Why <paramref name="paths"/> cannot be ignored, or null: nothing selected in Changes, or a tracked file among them.</summary>
    public static string? Refusal(RepositorySnapshot? snapshot, IReadOnlyList<string> paths) =>
        paths.Count == 0 ? "Select untracked files in Changes first."
        : paths.Any(path => snapshot?.Find(path) is not { IsUntracked: true }) ? "Only untracked files can be ignored. Git keeps tracking a file it already tracks."
        : null;

    /// <summary>Follows the Changes pane's selection (its owner calls this once).</summary>
    public void Attach(ChangeSelectionViewModel selection)
    {
        _selection = selection;
        selection.PropertyChanged += OnSelectionChanged;
    }

    /// <summary>Takes the remembered destination without saving it again.</summary>
    public void Apply(IgnoreDestination destination) => _destination = Enum.IsDefined(destination) ? destination : IgnoreDestination.Repository;

    /// <summary>The dialog for <paramref name="form"/>; Ignore is off while there are no lines to write.</summary>
    public static DialogViewModel Dialog(IgnoreForm form)
    {
        var dialog = new DialogViewModel(form.Title)
        {
            Subtitle = "Git stops listing them as changes. The files stay on disk as they are.",
            Body = form
        };
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Ignore", DialogViewModel.Confirmed, DialogButtonKind.Primary, () => form.HasLines);
        form.PropertyChanged += (_, _) => dialog.RefreshButtons();
        return dialog;
    }

    private async Task RequestAsync()
    {
        if (_sessions.Current is not { } snapshot || _selection is null || Paths is not { Count: > 0 } paths)
        {
            return;
        }

        var folder = _selection.Rows(ChangeSection.Working) is [ChangeFolderViewModel only] ? only.Path : null;
        var locations = new Dictionary<IgnoreDestination, string?>();
        foreach (var destination in Enum.GetValues<IgnoreDestination>())
        {
            locations[destination] = await _workflow.LocateAsync(destination);
        }

        var form = new IgnoreForm(paths, folder, _destination, locations);
        if (await _overlay.ShowAsync(Dialog(form)) != DialogViewModel.Confirmed)
        {
            return;
        }

        _destination = form.Destination;
        Raise(nameof(Destination));
        var saved = await _preferences.SetIgnoreDestinationAsync(_destination);
        var outcome = await _workflow.IgnoreAsync(form.Request(snapshot.Session.Id, snapshot.Revision));
        _state.Show(saved.Warning is { } warning ? outcome.WithWarnings([warning]) : outcome);
    }

    private void OnSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChangeSelectionViewModel.IsMultiple))
        {
            Refresh();
        }
    }

    private void OnChanged(object? sender, EventArgs e) => Refresh();

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => RunOnUiContext(Refresh);

    private void Refresh()
    {
        RequestCommand.RaiseCanExecuteChanged();
        Raise(nameof(Hint));
        Raise(nameof(Tooltip));
    }

    protected override void OnDisposed()
    {
        _state.IsBusyChanged -= OnChanged;
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        if (_selection is not null)
        {
            _selection.PropertyChanged -= OnSelectionChanged;
        }
    }
}
