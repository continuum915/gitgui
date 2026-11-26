using GitGui.Application.Abstractions;
using GitGui.Application.History;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.FileHistory;

/// <summary>One file's history as of <see cref="Scope"/>: the list from <see cref="Start"/>, newest <see cref="Take"/> commits.</summary>
public sealed record FileLogRequest(HistoryScope Scope, FileHistoryStart Start, string Path, int Take);

/// <summary>The list as read, and the file's uncommitted change when the list starts at HEAD (null otherwise, or none).</summary>
public sealed record FileHistoryRead(FileHistoryPage Page, GitCommitFile? Uncommitted);

/// <summary>A row's diff: a commit's change to the file against its first parent, or with no revision the uncommitted change (HEAD to the working file).</summary>
public sealed record FileDiffRequest(HistoryScope Scope, FileRevision? Revision, string Path);

/// <summary>Blame of the file as of a commit, or with no commit id the working file.</summary>
public sealed record FileBlameRequest(HistoryScope Scope, string? CommitId, string Path, bool IgnoreWhitespace);

public interface IFileHistoryWorkflow
{
    /// <summary>The scope of the open repository, or null when none is open.</summary>
    HistoryScope? CurrentScope { get; }

    /// <summary>Reads never take the operation lock. Cancellation surfaces as OperationCanceledException.</summary>
    Task<HistoryResult<FileHistoryRead>> LoadAsync(FileLogRequest request, CancellationToken cancellationToken = default);

    Task<HistoryResult<GitDiffContent>> LoadDiffAsync(FileDiffRequest request, CancellationToken cancellationToken = default);

    Task<HistoryResult<BlameFile>> LoadBlameAsync(FileBlameRequest request, CancellationToken cancellationToken = default);

    /// <summary>Every file tracked at HEAD, for the palette's Files section.</summary>
    Task<HistoryResult<IReadOnlyList<string>>> LoadTrackedFilesAsync(HistoryScope scope, CancellationToken cancellationToken = default);
}

/// <summary>
/// File history and blame reads. Read-only: no operation lock and no <c>MutationPlan</c>. A read is
/// bound to its session, and also to HEAD when it depends on HEAD (a list from HEAD, the uncommitted diff, the working
/// file's blame); it comes back <see cref="HistoryStatus.Obsolete"/> when that moved while Git ran.
/// </summary>
public sealed class FileHistoryWorkflow : IFileHistoryWorkflow
{
    private readonly IRepositorySessionService _sessions;
    private readonly IGitFileHistoryService _files;
    private readonly IGitBlameService _blame;
    private readonly IGitHistoryService _history;
    private readonly IGitDiffService _diffs;

    public FileHistoryWorkflow(IRepositorySessionService sessions, IGitFileHistoryService files, IGitBlameService blame, IGitHistoryService history, IGitDiffService diffs)
    {
        _sessions = sessions;
        _files = files;
        _blame = blame;
        _history = history;
        _diffs = diffs;
    }

    public HistoryScope? CurrentScope =>
        _sessions.Current is { } snapshot ? new HistoryScope(snapshot.Session.Id, snapshot.Status.Branch.HeadId) : null;

    public Task<HistoryResult<FileHistoryRead>> LoadAsync(FileLogRequest request, CancellationToken cancellationToken = default) =>
        ReadAsync(request.Scope, request.Start.IsHead, async (snapshot, token) =>
        {
            var page = await _files.LogAsync(snapshot.Session.Root, request.Start, request.Path, request.Take, snapshot.Session.Executable, token);
            var uncommitted = request.Start.IsHead
                ? await _files.UncommittedAsync(snapshot.Session.Root, request.Path, snapshot.Session.Executable, token)
                : null;
            return new FileHistoryRead(page, uncommitted);
        }, cancellationToken);

    public Task<HistoryResult<GitDiffContent>> LoadDiffAsync(FileDiffRequest request, CancellationToken cancellationToken = default) =>
        ReadAsync(request.Scope, request.Revision is null, (snapshot, token) => request.Revision is { } revision
            ? _history.GetFileDiffAsync(snapshot.Session.Root, revision.Commit.Id, revision.File, snapshot.Session.Executable, token)
            : _diffs.GetDiffAsync(snapshot.Session.Root, new GitDiffTarget(request.Path, null, GitDiffSide.Uncommitted), snapshot.Session.Executable, token),
            cancellationToken);

    public Task<HistoryResult<BlameFile>> LoadBlameAsync(FileBlameRequest request, CancellationToken cancellationToken = default) =>
        ReadAsync(request.Scope, request.CommitId is null, (snapshot, token) =>
            _blame.BlameAsync(snapshot.Session.Root, request.CommitId, request.Path, request.IgnoreWhitespace, snapshot.Session.Executable, token),
            cancellationToken);

    public Task<HistoryResult<IReadOnlyList<string>>> LoadTrackedFilesAsync(HistoryScope scope, CancellationToken cancellationToken = default) =>
        ReadAsync(scope, false, (snapshot, token) => _files.TrackedFilesAsync(snapshot.Session.Root, snapshot.Session.Executable, token), cancellationToken);

    private async Task<HistoryResult<T>> ReadAsync<T>(
        HistoryScope scope,
        bool followsHead,
        Func<RepositorySnapshot, CancellationToken, Task<T>> read,
        CancellationToken cancellationToken)
        where T : class
    {
        if (_sessions.Current is not { } snapshot || !Matches(snapshot, scope, followsHead))
        {
            return new HistoryResult<T>(HistoryStatus.Obsolete);
        }

        try
        {
            var value = await read(snapshot, cancellationToken);

            // The repository may have moved on while Git was running.
            return _sessions.Current is { } now && Matches(now, scope, followsHead)
                ? new HistoryResult<T>(HistoryStatus.Loaded, value)
                : new HistoryResult<T>(HistoryStatus.Obsolete);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var details = exception is GitCommandException git ? git.Details : null;
            return new HistoryResult<T>(HistoryStatus.Failed, Message: exception.Message, Details: details);
        }
    }

    private static bool Matches(RepositorySnapshot snapshot, HistoryScope scope, bool followsHead) =>
        snapshot.Session.Id == scope.SessionId && (!followsHead || snapshot.Status.Branch.HeadId == scope.HeadId);
}
