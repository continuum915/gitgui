using GitGui.App.Commands;
using GitGui.Application.Sessions;
using GitGui.Application.Tags;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Push tag (a row's button) and Push all tags (the TAGS header), with the window's progress and Cancel like any push. Also
/// runs the push the Create tag dialog asks for. Never forces: a tag that already exists on the remote with another commit
/// is refused by Git, and the toast says why.
/// </summary>
public sealed class TagPushViewModel : ViewModelBase
{
    private readonly ITagWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;

    public TagPushViewModel(ITagWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        PushCommand = new AsyncActionCommand(row => PushAsync((row as SidebarTagRow)?.Name ?? row as string), state.Report, row => Hint is null && (row is SidebarTagRow or string));
        PushAllCommand = new AsyncActionCommand(_ => PushAsync(null), state.Report, _ => Hint is null);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Parameter: a <see cref="SidebarTagRow"/> or a tag name.</summary>
    public AsyncActionCommand PushCommand { get; }

    public AsyncActionCommand PushAllCommand { get; }

    /// <summary>Why nothing can be pushed right now (no repository, busy, stale), or null.</summary>
    public string? Hint => RemoteAvailability.Reason(_sessions.Current, _state.IsBusy);

    /// <summary>Pushes <paramref name="name"/>, or every tag when null; shows the outcome and returns it.</summary>
    public async Task<Application.Operations.OperationOutcome?> PushAsync(string? name)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return null;
        }

        var progress = new Progress<GitProgress>(report => _state.Progress = report);
        var outcome = await _workflow.PushAsync(new TagPushRequest(snapshot.Session.Id, snapshot.Revision, name, progress));
        _state.Show(outcome);
        return outcome;
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => OnBusyChanged(sender, EventArgs.Empty);

    private void OnBusyChanged(object? sender, EventArgs e) =>
        RunOnUiContext(() =>
        {
            PushCommand.RaiseCanExecuteChanged();
            PushAllCommand.RaiseCanExecuteChanged();
            Raise(nameof(Hint));
        });

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnBusyChanged;
    }
}
