using GitGui.Application.Abstractions;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Tags;

public enum TagReadStatus
{
    Loaded,

    /// <summary>The repository changed while Git ran; the result must not be shown.</summary>
    Obsolete,

    Failed
}

public sealed record TagResult(TagReadStatus Status, IReadOnlyList<GitTag>? Tags = null, string? Message = null);

/// <summary>What a tag read was issued against: the list is only current for one snapshot revision.</summary>
public sealed record TagScope(Guid SessionId, int Revision);

/// <summary>The repository's tags for the sidebar. Reads never take the operation lock.</summary>
public interface ITagWorkflow
{
    /// <summary>The scope of the currently open repository, or null when none is open.</summary>
    TagScope? CurrentScope { get; }

    /// <summary>Cancellation surfaces as OperationCanceledException.</summary>
    Task<TagResult> LoadAsync(TagScope scope, CancellationToken cancellationToken = default);
}

public sealed class TagWorkflow : ITagWorkflow
{
    private readonly IRepositorySessionService _sessions;
    private readonly IGitTagService _tags;

    public TagWorkflow(IRepositorySessionService sessions, IGitTagService tags)
    {
        _sessions = sessions;
        _tags = tags;
    }

    public TagScope? CurrentScope =>
        _sessions.Current is { } snapshot ? new TagScope(snapshot.Session.Id, snapshot.Revision) : null;

    public async Task<TagResult> LoadAsync(TagScope scope, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot || !Matches(snapshot, scope))
        {
            return new TagResult(TagReadStatus.Obsolete);
        }

        try
        {
            var tags = await _tags.ListAsync(snapshot.Session.Root, snapshot.Session.Executable, cancellationToken);
            return _sessions.Current is { } now && Matches(now, scope)
                ? new TagResult(TagReadStatus.Loaded, tags)
                : new TagResult(TagReadStatus.Obsolete);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new TagResult(TagReadStatus.Failed, Message: exception.Message);
        }
    }

    private static bool Matches(RepositorySnapshot snapshot, TagScope scope) =>
        snapshot.Session.Id == scope.SessionId && snapshot.Revision == scope.Revision;
}
