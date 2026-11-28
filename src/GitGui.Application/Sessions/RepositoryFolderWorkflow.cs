using System.ComponentModel;
using GitGui.Application.Abstractions;
using GitGui.Application.Operations;

namespace GitGui.Application.Sessions;

/// <summary>
/// The open repository's folder in other apps: the file manager and a terminal. Each returns null when it opened
/// (nothing to report), otherwise why it could not. They run no Git and need no operation lease: they change nothing.
/// </summary>
public interface IRepositoryFolderWorkflow
{
    /// <summary>Shows the open repository's folder in the platform's file manager.</summary>
    OperationOutcome? OpenInExplorer();

    /// <summary>Opens a terminal in the open repository's folder (the worktree's own folder in a worktree).</summary>
    OperationOutcome? OpenInTerminal();
}

public sealed class RepositoryFolderWorkflow : IRepositoryFolderWorkflow
{
    private readonly IRepositorySessionService _sessions;
    private readonly IFileExplorer _explorer;
    private readonly ITerminalLauncher _terminal;

    public RepositoryFolderWorkflow(IRepositorySessionService sessions, IFileExplorer explorer, ITerminalLauncher terminal)
    {
        _sessions = sessions;
        _explorer = explorer;
        _terminal = terminal;
    }

    public OperationOutcome? OpenInExplorer() => Open("Open in Explorer", "Could not open the folder", _explorer.OpenFolder);

    public OperationOutcome? OpenInTerminal() => Open("Open in Terminal", "Could not open a terminal", _terminal.OpenAt);

    private OperationOutcome? Open(string operation, string failure, Action<string> open)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return OperationOutcome.Rejected(operation, "Open a repository first.");
        }

        try
        {
            open(snapshot.Session.Root);
            return null;
        }
        catch (Exception exception) when (exception is IOException or Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            return OperationOutcome.Failed(operation, $"{failure}: {exception.Message}", exception.ToString());
        }
    }
}
