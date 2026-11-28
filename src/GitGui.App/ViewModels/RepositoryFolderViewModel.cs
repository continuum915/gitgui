using GitGui.App.Commands;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>The open repository's folder on disk: Open in Explorer (toolbar button, palette, Ctrl+Shift+E).</summary>
public sealed class RepositoryFolderViewModel : ViewModelBase
{
    private readonly IRepositoryFolderWorkflow _folder;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;

    public RepositoryFolderViewModel(IRepositoryFolderWorkflow folder, IRepositorySessionService sessions, OperationStateViewModel state)
    {
        _folder = folder;
        _sessions = sessions;
        _state = state;
        _sessions.SnapshotChanged += OnSnapshotChanged;

        // Not gated on busy: it reads nothing and runs no Git, so it is safe during a fetch or rebase.
        OpenInExplorerCommand = new AsyncActionCommand(_ => OpenInExplorer(), state.Report, _ => _sessions.Current is not null);
    }

    public AsyncActionCommand OpenInExplorerCommand { get; }

    private Task OpenInExplorer()
    {
        if (_folder.OpenInExplorer() is { } outcome)
        {
            _state.Show(outcome);
        }

        return Task.CompletedTask;
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => OpenInExplorerCommand.RaiseCanExecuteChanged();

    protected override void OnDisposed() => _sessions.SnapshotChanged -= OnSnapshotChanged;
}
