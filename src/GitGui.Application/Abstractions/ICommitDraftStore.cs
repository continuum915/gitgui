using GitGui.Domain.App;

namespace GitGui.Application.Abstractions;

public interface ICommitDraftStore
{
    Task<CommitDraft> LoadAsync(string repositoryRoot, CancellationToken cancellationToken = default);

    /// <summary>Saves the draft; an empty draft removes the stored entry.</summary>
    Task SaveAsync(string repositoryRoot, CommitDraft draft, CancellationToken cancellationToken = default);
}
