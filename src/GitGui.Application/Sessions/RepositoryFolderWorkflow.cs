using System.ComponentModel;
using GitGui.Application.Abstractions;
using GitGui.Application.Operations;

namespace GitGui.Application.Sessions;

public interface IRepositoryFolderWorkflow
{
    /// <summary>
    /// Shows the open repository's folder in the platform's file manager. Null when it opened (nothing to report);
    /// otherwise why it could not. Runs no Git and needs no operation lease: it changes nothing.
    /// </summary>
    OperationOutcome? OpenInExplorer();
}

public sealed class RepositoryFolderWorkflow : IRepositoryFolderWorkflow
{
    private const string Operation = "Open in Explorer";

    private readonly IRepositorySessionService _sessions;
    private readonly IFileExplorer _explorer;

    public RepositoryFolderWorkflow(IRepositorySessionService sessions, IFileExplorer explorer)
    {
        _sessions = sessions;
        _explorer = explorer;
    }

    public OperationOutcome? OpenInExplorer()
    {
        if (_sessions.Current is not { } snapshot)
        {
            return OperationOutcome.Rejected(Operation, "Open a repository first.");
        }

        try
        {
            _explorer.OpenFolder(snapshot.Session.Root);
            return null;
        }
        catch (Exception exception) when (exception is IOException or Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            return OperationOutcome.Failed(Operation, $"Could not open the folder: {exception.Message}", exception.ToString());
        }
    }
}
