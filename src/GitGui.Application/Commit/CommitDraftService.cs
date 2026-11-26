using GitGui.Application.Abstractions;
using GitGui.Domain.App;

namespace GitGui.Application.Commit;

public interface ICommitDraftService
{
    /// <summary>Returns the saved draft, or an empty one if none exists or it cannot be read.</summary>
    Task<CommitDraft> LoadAsync(string repositoryRoot, CancellationToken cancellationToken = default);

    /// <summary>Saves the draft. Returns a warning on failure; drafts are a convenience, never a blocker.</summary>
    Task<string?> SaveAsync(string repositoryRoot, CommitDraft draft, CancellationToken cancellationToken = default);
}

public sealed class CommitDraftService : ICommitDraftService
{
    private readonly ICommitDraftStore _store;

    public CommitDraftService(ICommitDraftStore store)
    {
        _store = store;
    }

    public async Task<CommitDraft> LoadAsync(string repositoryRoot, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _store.LoadAsync(repositoryRoot, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return CommitDraft.Empty;
        }
    }

    public async Task<string?> SaveAsync(string repositoryRoot, CommitDraft draft, CancellationToken cancellationToken = default)
    {
        try
        {
            await _store.SaveAsync(repositoryRoot, draft, cancellationToken);
            return null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return $"Your draft message could not be saved: {exception.Message}";
        }
    }
}
