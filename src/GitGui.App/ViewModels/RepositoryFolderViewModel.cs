using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>
/// The open repository's folder on disk: Open in Explorer (Ctrl+Shift+E) and Open in Terminal (Ctrl+Shift+T), from the
/// repository picker, the palette and the shortcuts.
/// </summary>
public sealed class RepositoryFolderViewModel : ViewModelBase
{
    private readonly IRepositoryFolderWorkflow _folder;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;

    public RepositoryFolderViewModel(IRepositoryFolderWorkflow folder, IRepositorySessionService sessions, OperationStateViewModel state, TerminalChoiceViewModel terminal)
    {
        _folder = folder;
        Terminal = terminal;
        _sessions = sessions;
        _state = state;
        _sessions.SnapshotChanged += OnSnapshotChanged;

        // Not gated on busy: they read nothing and run no Git, so they are safe during a fetch or rebase.
        OpenInExplorerCommand = new AsyncActionCommand(_ => Run(_folder.OpenInExplorer), state.Report, _ => _sessions.Current is not null);
        OpenInTerminalCommand = new AsyncActionCommand(_ => Run(() => _folder.OpenInTerminal(Terminal.Choice)), state.Report, _ => _sessions.Current is not null);
        OpenFolderInExplorerCommand = new AsyncActionCommand(path => Run(() => _folder.OpenInExplorer((string)path!)), state.Report, path => path is string);
        OpenFolderInTerminalCommand = new AsyncActionCommand(path => Run(() => _folder.OpenInTerminal(Terminal.Choice, (string)path!)), state.Report, path => path is string);
    }

    /// <summary>Which terminal Open in Terminal starts (Settings → General).</summary>
    public TerminalChoiceViewModel Terminal { get; }

    public AsyncActionCommand OpenInExplorerCommand { get; }

    public AsyncActionCommand OpenInTerminalCommand { get; }

    /// <summary>Parameter: a folder path (any worktree or clone, open or not).</summary>
    public AsyncActionCommand OpenFolderInExplorerCommand { get; }

    /// <summary>Parameter: a folder path (any worktree or clone, open or not).</summary>
    public AsyncActionCommand OpenFolderInTerminalCommand { get; }

    private Task Run(Func<OperationOutcome?> open)
    {
        if (open() is { } outcome)
        {
            _state.Show(outcome);
        }

        return Task.CompletedTask;
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot)
    {
        OpenInExplorerCommand.RaiseCanExecuteChanged();
        OpenInTerminalCommand.RaiseCanExecuteChanged();
    }

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        Terminal.Dispose();
    }
}
