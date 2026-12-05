using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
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

/// <summary>
/// Tag <paramref name="CommitId"/> as <paramref name="Name"/>: annotated when <paramref name="Message"/> has text, else
/// lightweight. Bound to the session and snapshot revision the user saw.
/// </summary>
public sealed record TagCreateRequest(Guid SessionId, int Revision, string Name, string? Message, string CommitId);

/// <summary>What a tag read was issued against: the list is only current for one snapshot revision.</summary>
public sealed record TagScope(Guid SessionId, int Revision);

/// <summary>The repository's tags: the sidebar's list (reads never take the operation lock) and the writes on them.</summary>
public interface ITagWorkflow
{
    /// <summary>The scope of the currently open repository, or null when none is open.</summary>
    TagScope? CurrentScope { get; }

    /// <summary>Cancellation surfaces as OperationCanceledException.</summary>
    Task<TagResult> LoadAsync(TagScope scope, CancellationToken cancellationToken = default);

    /// <summary>Creates a tag; refused when the name is taken or not a valid tag name.</summary>
    Task<OperationOutcome> CreateAsync(TagCreateRequest request, CancellationToken cancellationToken = default);
}

public sealed class TagWorkflow : ITagWorkflow
{
    private readonly IRepositorySessionService _sessions;
    private readonly MutationRunner _runner;
    private readonly IGitTagService _tags;

    public TagWorkflow(IRepositorySessionService sessions, MutationRunner runner, IGitTagService tags)
    {
        _sessions = sessions;
        _runner = runner;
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

    public Task<OperationOutcome> CreateAsync(TagCreateRequest request, CancellationToken cancellationToken = default)
    {
        var name = request.Name.Trim();
        var message = string.IsNullOrWhiteSpace(request.Message) ? null : request.Message.Trim();
        var shortId = request.CommitId.Length <= 8 ? request.CommitId : request.CommitId[..8];
        var plan = new MutationPlan(
            "Create tag",
            request.SessionId,
            request.Revision,
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                if (!await _tags.IsValidNameAsync(session.Root, name, session.Executable, token))
                {
                    return TagNames.Invalid(name);
                }

                var tags = await _tags.ListAsync(session.Root, session.Executable, token);
                return tags.Any(tag => tag.Name == name) ? TagNames.Taken(name) : null;
            },
            async (snapshot, token) =>
            {
                await _tags.CreateAsync(snapshot.Session.Root, name, message, request.CommitId, snapshot.Session.Executable, token);
                return $"Created {(message is null ? "tag" : "annotated tag")} {name} at {shortId}.";
            });
        return _runner.RunAsync(plan, cancellationToken);
    }

    private static bool Matches(RepositorySnapshot snapshot, TagScope scope) =>
        snapshot.Session.Id == scope.SessionId && snapshot.Revision == scope.Revision;
}

/// <summary>Why a tag name can't be used, in the words the dialog and the refusal share.</summary>
public static class TagNames
{
    public static string Invalid(string name) =>
        $"'{name}' is not a valid tag name. Avoid spaces, '~', '^', ':', '?', '*', '[', '..', a leading '-', and a trailing '.' or '.lock'.";

    public static string Taken(string name) => $"A tag named '{name}' already exists. Choose another name; nothing was created.";
}
