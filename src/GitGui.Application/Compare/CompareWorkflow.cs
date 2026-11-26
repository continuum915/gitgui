using GitGui.Application.Abstractions;
using GitGui.Application.Diff;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Compare;

/// <summary>What to compare: two sides of the open clone, with or without uncommitted changes.</summary>
public sealed record CompareRequest(Guid SessionId, CompareSideSpec A, CompareSideSpec B, bool IncludeUncommitted);

/// <summary>
/// Both sides as read, where they forked, the files of each of the three views, the files changed on both sides since
/// the base, and the conflict check. Every view is read at once, so switching views needs no Git.
/// </summary>
public sealed record CompareResult(CompareRequest Request, CompareSides Sides, CompareLists Lists, CompareConflicts Conflicts)
{
    public CompareSide A => Sides.A;

    public CompareSide B => Sides.B;

    public CompareBase? Base => Sides.Base;

    public IReadOnlySet<string> BothChanged => Lists.BothChanged;

    public CompareFileList Files(CompareView view) => view switch
    {
        CompareView.ASinceBase => Lists.ASinceBase,
        CompareView.BSinceBase => Lists.BSinceBase,
        _ => Lists.AB
    };

    /// <summary>The trees a view compares, or null when it needs a base and there is none.</summary>
    public (string From, string To)? Trees(CompareView view) => view switch
    {
        CompareView.AB => (A.TreeId, B.TreeId),
        CompareView.ASinceBase when Base is { } fork => (fork.BaseId, A.TreeId),
        CompareView.BSinceBase when Base is { } fork => (fork.BaseId, B.TreeId),
        _ => null
    };
}

/// <summary>Both sides as read, and where they forked (null without common history).</summary>
public sealed record CompareSides(CompareSide A, CompareSide B, CompareBase? Base);

/// <summary>The three views' files, and the paths changed on both sides since the base.</summary>
public sealed record CompareLists(CompareFileList AB, CompareFileList ASinceBase, CompareFileList BSinceBase, IReadOnlySet<string> BothChanged);

public enum CompareReadStatus
{
    Loaded,

    /// <summary>Another repository was opened while Git ran; the result must not be shown.</summary>
    Obsolete,

    Failed
}

public sealed record CompareRead(CompareReadStatus Status, CompareResult? Value = null, string? Message = null, string? Details = null);

/// <summary>The sides the pickers offer: the clone's worktrees (missing and bare ones left out) and its branches.</summary>
public sealed record CompareOptions(string OpenRoot, IReadOnlyList<GitWorktree> Worktrees, IReadOnlyList<GitBranch> Branches, string? Message = null);

public sealed record CompareFileRequest(Guid SessionId, string FromTree, string ToTree, GitCommitFile File);

public interface ICompareWorkflow
{
    /// <summary>The open session, or null when no repository is open.</summary>
    Guid? CurrentSessionId { get; }

    /// <summary>The worktrees and branches to choose from; null when no repository is open.</summary>
    Task<CompareOptions?> OptionsAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads both sides and everything the pane shows. Never takes the operation lock; changes nothing.</summary>
    Task<CompareRead> ReadAsync(CompareRequest request, CancellationToken cancellationToken = default);

    Task<DiffResult> LoadFileDiffAsync(CompareFileRequest request, CancellationToken cancellationToken = default);
}

public sealed class CompareWorkflow : ICompareWorkflow
{
    private readonly IRepositorySessionService _sessions;
    private readonly IGitCompareService _compare;
    private readonly IGitWorktreeService _worktrees;
    private readonly IGitBranchService _branches;

    public CompareWorkflow(IRepositorySessionService sessions, IGitCompareService compare, IGitWorktreeService worktrees, IGitBranchService branches)
    {
        _sessions = sessions;
        _compare = compare;
        _worktrees = worktrees;
        _branches = branches;
    }

    public Guid? CurrentSessionId => _sessions.Current?.Session.Id;

    public async Task<CompareOptions?> OptionsAsync(CancellationToken cancellationToken = default)
    {
        if (_sessions.Current?.Session is not { } session)
        {
            return null;
        }

        try
        {
            var worktrees = await _worktrees.ListAsync(session.Root, session.Executable, cancellationToken);
            var branches = await _branches.ListAsync(session.Root, session.Executable, cancellationToken);
            return new CompareOptions(session.Root, worktrees.Where(w => !w.IsMissing && !w.IsBare).ToList(), branches);
        }
        catch (GitCommandException exception)
        {
            return new CompareOptions(session.Root, [], [], exception.Message);
        }
    }

    public async Task<CompareRead> ReadAsync(CompareRequest request, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current?.Session is not { } session || session.Id != request.SessionId)
        {
            return new CompareRead(CompareReadStatus.Obsolete);
        }

        try
        {
            var reader = new CompareReader(_compare, session, cancellationToken);
            var result = await reader.ReadAsync(request);
            return _sessions.Current?.Session.Id == request.SessionId
                ? new CompareRead(CompareReadStatus.Loaded, result)
                : new CompareRead(CompareReadStatus.Obsolete);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new CompareRead(CompareReadStatus.Failed, Message: exception.Message, Details: (exception as GitCommandException)?.Details);
        }
    }

    public async Task<DiffResult> LoadFileDiffAsync(CompareFileRequest request, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current?.Session is not { } session || session.Id != request.SessionId)
        {
            return new DiffResult(DiffStatus.Obsolete);
        }

        try
        {
            var content = await _compare.FileDiffAsync(session.Root, request.FromTree, request.ToTree, request.File, session.Executable, cancellationToken);
            return new DiffResult(DiffStatus.Loaded, content);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new DiffResult(DiffStatus.Failed, Message: exception.Message, Details: (exception as GitCommandException)?.Details);
        }
    }
}

/// <summary>One compare read against one session: both sides, the base, the three file lists and the conflict check.</summary>
internal sealed class CompareReader(IGitCompareService compare, RepositorySession session, CancellationToken token)
{
    public async Task<CompareResult> ReadAsync(CompareRequest request)
    {
        var a = await SideAsync(request.A, request.IncludeUncommitted);
        var b = await SideAsync(request.B, request.IncludeUncommitted);
        var fork = await compare.MergeBaseAsync(session.Root, a.HeadId, b.HeadId, session.Executable, token);
        var ab = await ListAsync(a.TreeId, b.TreeId);
        var sinceA = fork is null ? CompareFileList.Empty : await ListAsync(fork.BaseId, a.TreeId);
        var sinceB = fork is null ? CompareFileList.Empty : await ListAsync(fork.BaseId, b.TreeId);
        var both = sinceA.Files.Select(file => file.Path).Intersect(sinceB.Files.Select(file => file.Path), StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        var conflicts = fork is null
            ? CompareConflicts.NotRun(CompareConflictCheck.NoBase)
            : await compare.ConflictsAsync(session.Root, a, b, session.Executable, token);
        return new CompareResult(request, new CompareSides(a, b, fork), new CompareLists(ab, sinceA, sinceB, both), conflicts);
    }

    private Task<CompareSide> SideAsync(CompareSideSpec spec, bool includeUncommitted) => spec.IsWorktree
        ? compare.SnapshotAsync(spec.Value, includeUncommitted, session.Executable, token)
        : compare.ResolveAsync(session.Root, spec.Value, session.Executable, token);

    private Task<CompareFileList> ListAsync(string from, string to) => compare.ListAsync(session.Root, from, to, session.Executable, token);
}
