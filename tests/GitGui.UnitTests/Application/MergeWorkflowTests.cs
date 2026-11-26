using GitGui.Application.Merge;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>The merge workflow's checks, messages and warnings over a scripted merge service.</summary>
public sealed class MergeWorkflowTests
{
    private const string Feature = "refs/heads/feature";
    private readonly Harness _h = new();

    private Task<MergeRun> MergeAsync(RepositorySnapshot snapshot, MergeMode mode = MergeMode.Default, MergePreview? preview = null) =>
        _h.Merges.MergeAsync(new MergeIntent(snapshot.Session.Id, snapshot.Revision, new MergeRequest(Feature, mode, false), preview ?? FakeMerge.Make(Feature), "feature"));

    [Fact]
    public void Unborn_branches_operations_in_progress_and_conflicts_are_refused()
    {
        var status = Harness.Status();
        Assert.Null(MergeWorkflow.Refusal(status));
        Assert.Contains("no commits yet", MergeWorkflow.Refusal(status with { Branch = status.Branch with { IsUnborn = true } }));
        Assert.Contains("A merge is in progress", MergeWorkflow.Refusal(status with { InProgressOperation = GitOperationKind.Merge }));
        Assert.Contains("Resolve the conflicts", MergeWorkflow.Refusal(Harness.Status(Harness.File("a.txt", GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true))));
    }

    [Theory]
    [InlineData(MergeOutcome.FastForwarded, "Fast-forwarded main to feature · 2 commits")]
    [InlineData(MergeOutcome.Committed, "Merged feature into main")]
    [InlineData(MergeOutcome.Squashed, "Squashed feature · the changes are staged, commit them to finish")]
    [InlineData(MergeOutcome.UpToDate, "main already contains feature. Nothing was changed.")]
    public async Task A_clean_merge_says_what_happened(MergeOutcome outcome, string message)
    {
        var snapshot = await _h.OpenAAsync();
        _h.Merge.Result = new MergeResult(outcome, []);

        var run = await MergeAsync(snapshot);

        Assert.True(run.Outcome.IsSuccess, run.Outcome.Message);
        Assert.Equal(message, run.Outcome.Message);
        Assert.Empty(run.Outcome.WarningList);
        Assert.Equal(new MergeRequest(Feature, MergeMode.Default, false), Assert.Single(_h.Merge.MergeCalls));
    }

    [Fact]
    public async Task Conflicts_are_a_warning_with_the_count_and_the_result()
    {
        var snapshot = await _h.OpenAAsync();
        _h.Merge.Result = new MergeResult(MergeOutcome.Conflicted, ["a.txt", "b.txt"]);

        var run = await MergeAsync(snapshot);

        Assert.Equal("Merge of feature stopped · 2 files have conflicts", run.Outcome.Message);
        Assert.Contains("merge tool", Assert.Single(run.Outcome.WarningList));
        Assert.Equal(MergeOutcome.Conflicted, run.Result!.Outcome);
    }

    [Fact]
    public async Task Stashed_changes_that_conflicted_are_a_warning_on_a_finished_merge()
    {
        var snapshot = await _h.OpenAAsync();
        _h.Merge.Result = new MergeResult(MergeOutcome.FastForwarded, ["README.md"], AutostashConflicted: true);

        var run = await MergeAsync(snapshot);

        Assert.StartsWith("Fast-forwarded", run.Outcome.Message);
        Assert.Equal("Your uncommitted changes conflicted in 1 file when they were put back. They are also kept as a stash.", Assert.Single(run.Outcome.WarningList));
    }

    [Fact]
    public async Task A_side_that_moved_since_the_preview_changes_nothing()
    {
        var snapshot = await _h.OpenAAsync();
        _h.Merge.Now = new MergeCommits("head", "someone-pushed");

        var run = await MergeAsync(snapshot);

        Assert.Equal(OperationStatus.Rejected, run.Outcome.Status);
        Assert.Contains("moved since the merge was previewed", run.Outcome.Message);
        Assert.Null(run.Result);
        Assert.Empty(_h.Merge.MergeCalls);
    }

    [Fact]
    public async Task A_refusal_from_git_is_a_warning_with_its_reason()
    {
        var snapshot = await _h.OpenAAsync();
        _h.Merge.MergeFailure = new GitCommandException("The merge would overwrite uncommitted changes.", new GitCommandResult(1, "", "error: ... would be overwritten"), isRefusal: true);

        var run = await MergeAsync(snapshot);

        Assert.Equal(OperationStatus.Rejected, run.Outcome.Status);
        Assert.Equal("The merge would overwrite uncommitted changes.", run.Outcome.Message);
        Assert.Contains("would be overwritten", run.Outcome.Details);
    }

    [Fact]
    public async Task A_preview_problem_comes_back_as_text_and_sources_leave_out_the_current_branch()
    {
        await _h.OpenAAsync();
        _h.Git.Branches.AddRange([new GitBranch("main", "refs/heads/main", "a") { IsCurrent = true }, new GitBranch("feature", Feature, "b")]);
        _h.Merge.PreviewFailure = new GitCommandException("refs/heads/gone no longer names a commit.", new GitCommandResult(1, "", ""), isRefusal: true);

        var preview = await _h.Merges.PreviewAsync("refs/heads/gone");
        var sources = await _h.Merges.SourcesAsync();

        Assert.Null(preview.Preview);
        Assert.Equal("refs/heads/gone no longer names a commit.", preview.Problem);
        Assert.Equal("feature", Assert.Single(sources.Branches).Name);
    }
}
