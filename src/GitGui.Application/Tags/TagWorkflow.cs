using GitGui.Application.Abstractions;
using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Application.Remote;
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

/// <summary>Push the tag <paramref name="Name"/>, or every tag when it is null, to origin (or the only remote).</summary>
public sealed record TagPushRequest(Guid SessionId, int Revision, string? Name, IProgress<GitProgress>? Progress = null);

/// <summary>
/// Where a tag can be deleted on the remote: the remote tags go to (null when there is none to choose), whether it has the
/// tag (null when it could not be asked), and why not, in words for the dialog.
/// </summary>
public sealed record TagRemoteCheck(string? Remote, bool? HasTag, string? Problem);

/// <summary>Check out the tag <paramref name="Name"/>'s commit with no branch.</summary>
public sealed record TagCheckOutRequest(Guid SessionId, int Revision, string Name)
{
    /// <summary>What to do with local changes that would block the checkout.</summary>
    public SwitchStashChoice Stash { get; init; } = SwitchStashChoice.None;
}

/// <summary>Delete <paramref name="Name"/> here and/or on <paramref name="Remote"/> (null: not on a remote).</summary>
public sealed record TagDeleteRequest(Guid SessionId, int Revision, string Name, bool Here, string? Remote)
{
    /// <summary>The remote delete's progress lines, if anyone shows them.</summary>
    public IProgress<GitProgress>? Progress { get; init; }
}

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

    /// <summary>Pushes one tag or all of them; refused without a remote to push to, or when the tag is gone.</summary>
    Task<OperationOutcome> PushAsync(TagPushRequest request, CancellationToken cancellationToken = default);

    /// <summary>Asks the remote tags go to whether it has <paramref name="name"/> (a network call; no lock). Never throws but for cancellation.</summary>
    Task<TagRemoteCheck> CheckRemoteAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Checks out a tag's commit with no branch (detached HEAD); refused while a merge or rebase is in progress.</summary>
    Task<OperationOutcome> CheckOutDetachedAsync(TagCheckOutRequest request, CancellationToken cancellationToken = default);

    /// <summary>The changed files that would block checking out the tag <paramref name="name"/>.</summary>
    Task<IReadOnlyList<GitFileStatus>> BlockersAsync(RepositorySnapshot snapshot, string name, CancellationToken cancellationToken = default);

    /// <summary>Deletes a tag on the remote first, then here, so a failed remote delete keeps the tag here.</summary>
    Task<OperationOutcome> DeleteAsync(TagDeleteRequest request, CancellationToken cancellationToken = default);
}

public sealed class TagWorkflow : ITagWorkflow
{
    private readonly IRepositorySessionService _sessions;
    private readonly MutationRunner _runner;
    private readonly IGitTagService _tags;
    private readonly StashedSwitch _stashed;

    public TagWorkflow(IRepositorySessionService sessions, MutationRunner runner, IGitTagService tags, StashedSwitch stashed)
    {
        _stashed = stashed;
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

    public Task<OperationOutcome> PushAsync(TagPushRequest request, CancellationToken cancellationToken = default)
    {
        string? remote = null;
        var operation = request.Name is null ? "Push tags" : "Push tag";
        var progress = new RemoteProgressTracker(request.Progress);
        var plan = new MutationPlan(
            operation,
            request.SessionId,
            request.Revision,
            async (snapshot, token) =>
            {
                var session = snapshot.Session;
                var remotes = await _tags.ListRemotesAsync(session.Root, session.Executable, token);
                remote = TagRemote(remotes);
                if (remote is null)
                {
                    return remotes.Count == 0
                        ? "This repository has no remote. Add one in a terminal (git remote add origin <url>), then push."
                        : "This repository has several remotes and none is called origin. Push the tag in a terminal (git push <remote> <tag>).";
                }

                var tags = await _tags.ListAsync(session.Root, session.Executable, token);
                return request.Name switch
                {
                    null when tags.Count == 0 => "There are no tags to push.",
                    { } name when tags.All(tag => tag.Name != name) => $"The tag {name} no longer exists; nothing was pushed.",
                    _ => null
                };
            },
            async (snapshot, token) =>
            {
                await _tags.PushAsync(snapshot.Session.Root, remote!, request.Name, progress, snapshot.Session.Executable, token);
                return request.Name is { } name ? $"Pushed {name} to {remote}." : $"Pushed all tags to {remote}.";
            })
        {
            Timeout = RemoteTimeouts.Network,
            Interrupted = () => RemoteCancels.Push(operation, remote, progress),
            ReReadAfterInterrupt = true
        };
        return _runner.RunAsync(plan, cancellationToken);
    }

    public async Task<TagRemoteCheck> CheckRemoteAsync(string name, CancellationToken cancellationToken = default)
    {
        if (_sessions.Current is not { } snapshot)
        {
            return new TagRemoteCheck(null, null, "No repository is open.");
        }

        var (root, executable) = (snapshot.Session.Root, snapshot.Session.Executable);
        try
        {
            if (TagRemote(await _tags.ListRemotesAsync(root, executable, cancellationToken)) is not { } remote)
            {
                return new TagRemoteCheck(null, null, "There is no origin to delete it on.");
            }

            var has = await _tags.ExistsOnRemoteAsync(root, remote, name, executable, cancellationToken);
            return new TagRemoteCheck(remote, has, has ? null : $"{name} is not on {remote}.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new TagRemoteCheck(null, null, $"Couldn't ask the remote: {exception.Message}");
        }
    }

    public Task<IReadOnlyList<GitFileStatus>> BlockersAsync(RepositorySnapshot snapshot, string name, CancellationToken cancellationToken = default) =>
        _stashed.BlockersAsync(snapshot, $"refs/tags/{name}", cancellationToken);

    public Task<OperationOutcome> CheckOutDetachedAsync(TagCheckOutRequest request, CancellationToken cancellationToken = default)
    {
        var name = request.Name;
        var plan = new MutationPlan(
            "Check out tag",
            request.SessionId,
            request.Revision,
            async (snapshot, token) =>
            {
                if (StashedSwitch.Refusal(request.Stash, snapshot) is { } unstashable)
                {
                    return unstashable;
                }

                if (snapshot.Status.InProgressOperation != GitOperationKind.None)
                {
                    return $"{snapshot.Status.InProgressOperation.WithArticle()} is in progress. Finish it, or abort it from the bar above, before checking out a tag.";
                }

                var tags = await _tags.ListAsync(snapshot.Session.Root, snapshot.Session.Executable, token);
                return tags.Any(tag => tag.Name == name) ? null : $"The tag {name} no longer exists; nothing was checked out.";
            },
            async (snapshot, token) =>
            {
                var message = await _stashed.RunAsync(
                    request.Stash, name, snapshot, t => _tags.CheckOutDetachedAsync(snapshot.Session.Root, name, snapshot.Session.Executable, t), $"Checked out {name}", token);
                return $"{message.TrimEnd('.')}. HEAD is detached: commits made now belong to no branch until you create one.";
            })
        {
            Interrupted = !request.Stash.Stashes ? null : () => StashedSwitch.Interrupted(name)
        };
        return _runner.RunAsync(plan, cancellationToken);
    }

    public Task<OperationOutcome> DeleteAsync(TagDeleteRequest request, CancellationToken cancellationToken = default)
    {
        var name = request.Name;
        var remote = request.Remote;
        var operation = remote is null ? "Delete tag" : $"Delete tag on {remote}";
        var plan = new MutationPlan(
            operation,
            request.SessionId,
            request.Revision,
            async (snapshot, token) =>
            {
                if (!request.Here && remote is null)
                {
                    return "Choose where to delete the tag; nothing was deleted.";
                }

                var tags = await _tags.ListAsync(snapshot.Session.Root, snapshot.Session.Executable, token);
                return request.Here && tags.All(tag => tag.Name != name) ? $"The tag {name} no longer exists here; nothing was deleted." : null;
            },
            async (snapshot, token) =>
            {
                var (root, executable) = (snapshot.Session.Root, snapshot.Session.Executable);
                if (remote is not null)
                {
                    await _tags.DeleteOnRemoteAsync(root, remote, name, request.Progress, executable, token);
                }

                if (request.Here)
                {
                    await _tags.DeleteAsync(root, name, executable, token);
                }

                return Deleted(name, request.Here, remote);
            });
        if (remote is not null)
        {
            plan = plan with
            {
                Timeout = RemoteTimeouts.Network,
                Interrupted = () => RemoteCancels.DeleteOnRemote(remote, name),
                ReReadAfterInterrupt = true
            };
        }

        return _runner.RunAsync(plan, cancellationToken);
    }

    /// <summary>The toast after a delete: where the tag went, and that it stays here when only the remote's was deleted.</summary>
    public static string Deleted(string name, bool here, string? remote) => (here, remote) switch
    {
        (true, { } where) => $"Deleted {name} here and on {where}.",
        (true, null) => $"Deleted {name} here.",
        (_, { } where) => $"Deleted {name} on {where}. It is still here.",
        _ => $"Deleted {name}."
    };

    /// <summary>Tags go to origin, or to the only remote when there is just one; null when that leaves no choice.</summary>
    public static string? TagRemote(IReadOnlyList<string> remotes) =>
        remotes.Contains("origin") ? "origin" : remotes.Count == 1 ? remotes[0] : null;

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
