using System.ComponentModel;
using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Domain.App;

namespace GitGui.Application.Sessions;

/// <summary>
/// The open repository's folder in other apps: the file manager and a terminal. Each returns null when it opened
/// (nothing to report), otherwise why it could not. They run no Git and need no operation lease: they change nothing.
/// </summary>
public interface IRepositoryFolderWorkflow
{
    /// <summary>Shows the open repository's folder in the platform's file manager.</summary>
    OperationOutcome? OpenInExplorer();

    /// <summary>
    /// Opens <paramref name="choice"/> in the open repository's folder (the worktree's own folder in a worktree). When that
    /// terminal can't be used the detected one opens, and the outcome says so.
    /// </summary>
    OperationOutcome? OpenInTerminal(TerminalChoice choice);

    /// <summary>Why <paramref name="choice"/> can't be used on this machine, or null when it can.</summary>
    string? TerminalUnavailable(TerminalChoice choice);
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

    public OperationOutcome? OpenInTerminal(TerminalChoice choice) => Open("Open in Terminal", "Could not open a terminal", path => _terminal.OpenAt(path, choice));

    public string? TerminalUnavailable(TerminalChoice choice) => _terminal.Unavailable(choice);

    private OperationOutcome? Open(string operation, string failure, Action<string> open) =>
        Open(operation, failure, path =>
        {
            open(path);
            return null;
        });

    // open returns a note to show (the chosen terminal was replaced), or null when there is nothing to say.
    private OperationOutcome? Open(string operation, string failure, Func<string, string?> open)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return OperationOutcome.Rejected(operation, "Open a repository first.");
        }

        try
        {
            return open(snapshot.Session.Root) is { } note
                ? OperationOutcome.Succeeded(operation, "Opened a terminal.").WithWarnings([note])
                : null;
        }
        catch (Exception exception) when (exception is IOException or Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            return OperationOutcome.Failed(operation, $"{failure}: {exception.Message}", exception.ToString());
        }
    }
}
