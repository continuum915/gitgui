using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>Scripted merge previews and results. Its own class, like <see cref="FakeStash"/>.</summary>
internal sealed class FakeMerge : IGitMergeService
{
    /// <summary>Previews by source ref; a ref without one previews as a two-commit clean merge.</summary>
    public Dictionary<string, MergePreview> Previews { get; } = new();

    public List<string> PreviewCalls { get; } = new();

    public List<MergeRequest> MergeCalls { get; } = new();

    public MergeResult Result { get; set; } = new(MergeOutcome.Committed, []);

    public Exception? MergeFailure { get; set; }

    public Exception? PreviewFailure { get; set; }

    /// <summary>Runs after a merge, e.g. to change the fake status the refresh will read.</summary>
    public Action<MergeRequest>? Merged { get; set; }

    /// <summary>What <see cref="ReadCommitsAsync"/> returns; null means "as previewed" (nothing moved).</summary>
    public MergeCommits? Now { get; set; }

    public static MergePreview Make(string sourceRef, MergePreviewKind kind = MergePreviewKind.Clean, int commits = 2, params string[] conflicts) =>
        new(kind, commits, conflicts, new MergeCommits("head", sourceRef + "-tip"), MergeCommand.ShortName(sourceRef) ?? sourceRef);

    public Task<MergePreview> PreviewAsync(string repositoryPath, string sourceRef, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        PreviewCalls.Add(sourceRef);
        return PreviewFailure is null ? Task.FromResult(Preview(sourceRef)) : Task.FromException<MergePreview>(PreviewFailure);
    }

    public Task<MergeCommits> ReadCommitsAsync(string repositoryPath, string sourceRef, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(Now ?? Preview(sourceRef).Commits);

    public Task<MergeResult> MergeAsync(string repositoryPath, MergeRequest request, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        MergeCalls.Add(request);
        if (MergeFailure is not null)
        {
            return Task.FromException<MergeResult>(MergeFailure);
        }

        Merged?.Invoke(request);
        return Task.FromResult(Result);
    }

    public List<GitOperationKind> AbortCalls { get; } = new();

    public Exception? AbortFailure { get; set; }

    /// <summary>Runs after an abort, e.g. to clear the fake operation from the status.</summary>
    public Action<GitOperationKind>? Aborted { get; set; }

    public Task AbortAsync(string repositoryPath, GitOperationKind kind, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        AbortCalls.Add(kind);
        if (AbortFailure is not null)
        {
            return Task.FromException(AbortFailure);
        }

        Aborted?.Invoke(kind);
        return Task.CompletedTask;
    }

    /// <summary>What MERGE_MSG / SQUASH_MSG would hold; null when neither exists.</summary>
    public string? Message { get; set; }

    public int MessageReads { get; private set; }

    public Task<string?> ReadMergeMessageAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(Read());

    private string? Read()
    {
        MessageReads++;
        return Message;
    }

    private MergePreview Preview(string sourceRef) => Previews.TryGetValue(sourceRef, out var preview) ? preview : Make(sourceRef);
}
