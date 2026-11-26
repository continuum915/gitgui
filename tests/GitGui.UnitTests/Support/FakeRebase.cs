using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>Scripted rebase previews and results, and Continue/Skip calls. Its own class, like <see cref="FakeMerge"/>.</summary>
internal sealed class FakeRebase : IGitRebaseService
{
    /// <summary>Previews by onto ref; a ref without one previews as a clean two-commit replay.</summary>
    public Dictionary<string, RebasePreview> Previews { get; } = new();

    public List<string> PreviewCalls { get; } = new();

    public List<RebaseRequest> RebaseCalls { get; } = new();

    public RebaseResult Result { get; set; } = new(RebaseOutcome.Replayed, 2, 2, []);

    public Exception? RebaseFailure { get; set; }

    /// <summary>Runs after a rebase, e.g. to change the fake status the refresh will read.</summary>
    public Action<RebaseRequest>? Rebased { get; set; }

    /// <summary>What <see cref="ReadCommitsAsync"/> returns; null means "as previewed" (nothing moved).</summary>
    public RebaseCommits? Now { get; set; }

    /// <summary>Continue and Skip calls: the kind and "--continue" or "--skip".</summary>
    public List<(GitOperationKind Kind, string Option)> StepCalls { get; } = new();

    /// <summary>What the next Continue or Skip returns.</summary>
    public RebaseResult StepResult { get; set; } = new(RebaseOutcome.Replayed, 2, 2, []);

    public Exception? StepFailure { get; set; }

    /// <summary>Runs after Continue or Skip, e.g. to clear or advance the fake operation.</summary>
    public Action<GitOperationKind, string>? Stepped { get; set; }

    public static RebasePreview Make(string ontoRef, RebasePreviewKind kind = RebasePreviewKind.Replay, int commits = 2) =>
        new(kind, Enumerable.Range(1, kind is RebasePreviewKind.UpToDate or RebasePreviewKind.FastForward ? 0 : commits)
                .Select(index => new RebaseCommit($"{index:x2}{new string('a', 38)}", $"commit {index}")).ToList(),
            new RebaseCommits("head", ontoRef + "-tip"),
            MergeCommand.ShortName(ontoRef) ?? ontoRef)
        {
            FastForwardCount = kind == RebasePreviewKind.FastForward ? commits : 0
        };

    public Task<RebasePreview> PreviewAsync(string repositoryPath, string ontoRef, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        PreviewCalls.Add(ontoRef);
        return Task.FromResult(Preview(ontoRef));
    }

    public Task<RebaseCommits> ReadCommitsAsync(string repositoryPath, string ontoRef, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Task.FromResult(Now ?? Preview(ontoRef).Heads);

    public Task<RebaseResult> RebaseAsync(string repositoryPath, RebaseRequest request, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        RebaseCalls.Add(request);
        if (RebaseFailure is not null)
        {
            return Task.FromException<RebaseResult>(RebaseFailure);
        }

        Rebased?.Invoke(request);
        return Task.FromResult(Result);
    }

    public Task<RebaseResult> ContinueAsync(string repositoryPath, GitOperationKind kind, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Step(kind, "--continue");

    public Task<RebaseResult> SkipAsync(string repositoryPath, GitOperationKind kind, GitExecutableInfo executable, CancellationToken cancellationToken = default) =>
        Step(kind, "--skip");

    private Task<RebaseResult> Step(GitOperationKind kind, string option)
    {
        StepCalls.Add((kind, option));
        if (StepFailure is not null)
        {
            return Task.FromException<RebaseResult>(StepFailure);
        }

        var result = StepResult; // read first, so Stepped can script the next call
        Stepped?.Invoke(kind, option);
        return Task.FromResult(result);
    }

    private RebasePreview Preview(string ontoRef) => Previews.TryGetValue(ontoRef, out var preview) ? preview : Make(ontoRef);
}
