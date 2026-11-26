using GitGui.Application.Abstractions;
using GitGui.Domain.App;

namespace GitGui.Infrastructure.Platform;

/// <summary>Per-repository commit drafts, keyed by canonical repository root.</summary>
public sealed class JsonCommitDraftStore : ICommitDraftStore
{
    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly StringComparer _keyComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public JsonCommitDraftStore(string? filePath = null)
    {
        _filePath = filePath ?? StatePaths.File("drafts.json");
    }

    public async Task<CommitDraft> LoadAsync(string repositoryRoot, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var drafts = await ReadAsync(cancellationToken);
            return drafts.TryGetValue(repositoryRoot, out var draft) ? draft : CommitDraft.Empty;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(string repositoryRoot, CommitDraft draft, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var drafts = await ReadAsync(cancellationToken);
            if (draft.IsEmpty)
            {
                drafts.Remove(repositoryRoot);
            }
            else
            {
                drafts[repositoryRoot] = draft;
            }

            await AtomicJsonFile.WriteAsync(_filePath, drafts, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Dictionary<string, CommitDraft>> ReadAsync(CancellationToken cancellationToken)
    {
        var stored = await AtomicJsonFile.ReadAsync<Dictionary<string, CommitDraft>>(_filePath, cancellationToken);
        return new Dictionary<string, CommitDraft>(stored ?? new(), _keyComparer);
    }
}
