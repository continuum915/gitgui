using GitGui.App.ViewModels;
using GitGui.Application.Rebase;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Continue and Skip… in the operation bar, the Skip confirmation, the palette rows and the composer.</summary>
public sealed class OperationStepsTests
{
    private const string Commit = "8b41e07a0000000000000000000000000000000000";
    private readonly Ui _ui = new();

    private OperationStepsViewModel Steps => _ui.Operation.Steps;

    private static GitFileStatus Conflict(string path) => Harness.File(path, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true);

    private static GitRepositoryStatus Paused(GitOperationKind kind, params GitFileStatus[] files) => Harness.Status(files) with
    {
        InProgressOperation = kind,
        Operation = new GitOperationProgress(kind)
        {
            Branch = "feature",
            Onto = "main",
            Source = Commit[..7],
            Step = 2,
            Total = 3,
            CurrentCommitId = Commit,
            CurrentSubject = "Record who changed each account"
        }
    };

    private async Task OpenAsync(GitRepositoryStatus status)
    {
        await _ui.H.OpenAAsync();
        _ui.H.Git.Statuses[Harness.RepoA] = status;
        await _ui.H.Sessions.RefreshAsync();
        await Ui.UntilAsync(() => _ui.Operation.IsVisible);
    }

    [Theory]
    [InlineData(GitOperationKind.Rebase, "Continue rebase")]
    [InlineData(GitOperationKind.CherryPick, "Continue cherry-pick")]
    [InlineData(GitOperationKind.Revert, "Continue revert")]
    public async Task Continue_waits_for_conflicts_for_each_kind(GitOperationKind kind, string label)
    {
        await OpenAsync(Paused(kind, Conflict("a.txt"), Conflict("b.txt")));

        Assert.True(Steps.IsVisible);
        Assert.Equal(label, Steps.ContinueLabel);
        Assert.Equal("Resolve 2 conflicts first", Steps.ContinueHint);
        Assert.False(Steps.ContinueCommand.CanExecute(null));
        Assert.True(Steps.SkipCommand.CanExecute(null));

        _ui.H.Git.Statuses[Harness.RepoA] = Paused(kind, Harness.StagedModified("a.txt")); // resolved and staged
        await _ui.H.Sessions.RefreshAsync();
        await Ui.UntilAsync(() => Steps.ContinueHint is null);
        Assert.StartsWith($"Commit this step with its original message and go on (git {kind.Noun()} --continue)", Steps.ContinueTooltip, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_merge_has_no_continue_or_skip()
    {
        await OpenAsync(Paused(GitOperationKind.Merge));

        Assert.False(Steps.IsVisible);
        Assert.False(Steps.SkipCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(GitOperationKind.Rebase, "It is left out of the rebased branch, and your resolutions for it are discarded.")]
    [InlineData(GitOperationKind.CherryPick, "It is not cherry-picked, and your resolutions for it are discarded.")]
    public void Skip_names_the_commit_and_warns(GitOperationKind kind, string warning)
    {
        var dialog = OperationStepsViewModel.SkipDialog(Paused(kind).Operation!);

        Assert.Equal("Skip 8b41e07 Record who changed each account?", dialog.Title);
        Assert.Equal(DialogTone.Warning, dialog.Tone);
        Assert.Equal(warning, Assert.Single(dialog.Callouts).Text);
        Assert.Equal($"git {kind.Noun()} --skip", dialog.Command);
        Assert.Equal("Skip this commit?", OperationStepsViewModel.SkipDialog(new GitOperationProgress(kind)).Title);
    }

    [Fact]
    public async Task Skip_asks_first_and_cancel_changes_nothing()
    {
        await OpenAsync(Paused(GitOperationKind.Rebase, Conflict("a.txt")));

        _ = Steps.SkipCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        _ui.Overlay.Dialog!.Buttons.Single(button => button.Result == "cancel").Command.Execute(null);
        await Ui.UntilAsync(() => !_ui.State.IsBusy && _ui.Overlay.Dialog is null);

        Assert.Empty(_ui.H.Rebase.StepCalls);
    }

    [Fact]
    public async Task Continue_that_stops_again_selects_the_next_conflict()
    {
        await OpenAsync(Paused(GitOperationKind.Rebase));
        _ui.H.Rebase.StepResult = new RebaseResult(RebaseOutcome.Stopped, 3, 3, ["b.txt"]);
        _ui.H.Rebase.Stepped = (_, _) => _ui.H.Git.Statuses[Harness.RepoA] = Paused(GitOperationKind.Rebase, Conflict("b.txt"));

        await Steps.ContinueCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Changes.SelectedWorking?.Path == "b.txt");

        Assert.Equal((GitOperationKind.Rebase, "--continue"), Assert.Single(_ui.H.Rebase.StepCalls));
        Assert.Equal("Stopped at commit 3 of 3 · 1 file has conflicts", _ui.Overlay.Toast!.Message);
        Assert.True(_ui.Overlay.Toast.IsWarning);
    }

    [Fact]
    public async Task A_finished_rebase_that_rewrote_pushed_commits_offers_force_push()
    {
        await OpenAsync(Paused(GitOperationKind.Rebase) with { Branch = new GitRepositoryBranchStatus("(detached)", null, 0, 0) });
        _ui.H.Rebase.StepResult = new RebaseResult(RebaseOutcome.Replayed, 3, 3, []) { RewroteUpstreamCommits = true };
        _ui.H.Rebase.Stepped = (_, _) => _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status() with { Branch = new GitRepositoryBranchStatus("feature", "origin/feature", 3, 2) };

        await Steps.ContinueCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is not null);

        Assert.Equal("Rebased feature onto main · 3 commits replayed", _ui.Overlay.Toast!.Message);
        Assert.Equal("Force push…", _ui.Overlay.Toast.Action?.Label);
    }

    [Theory]
    [InlineData(GitOperationKind.CherryPick, "Cherry-picked 8b41e07")]
    [InlineData(GitOperationKind.Revert, "Reverted 8b41e07")]
    public async Task A_finished_cherry_pick_or_revert_names_the_commit(GitOperationKind kind, string message)
    {
        await OpenAsync(Paused(kind, Harness.StagedModified("a.txt")));
        _ui.H.Rebase.Stepped = (_, _) => _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status();

        await Steps.ContinueCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is not null);

        Assert.Equal(message, _ui.Overlay.Toast!.Message);
        Assert.False(Steps.IsVisible);
    }

    [Theory]
    [InlineData(GitOperationKind.Rebase, "Rebased feature onto main · skipped 8b41e07")]
    [InlineData(GitOperationKind.CherryPick, "Skipped 8b41e07 · the cherry-pick is finished")]
    public void A_skip_that_finishes_names_the_commit_left_out(GitOperationKind kind, string message) =>
        Assert.Equal(message, ContinueWorkflow.Message(new RebaseResult(RebaseOutcome.Replayed, 3, 3, []), Paused(kind).Operation!, skipped: true));

    [Fact]
    public async Task A_step_the_bar_no_longer_shows_is_refused()
    {
        await OpenAsync(Paused(GitOperationKind.Rebase));
        var status = Paused(GitOperationKind.Rebase);
        var moved = status with { Operation = status.Operation! with { CurrentCommitId = "other" } };

        Assert.Contains("moved on since you looked", ContinueWorkflow.Refusal(moved, new OperationStepRequest(Guid.Empty, 0, GitOperationKind.Rebase, Commit)), StringComparison.Ordinal);
        Assert.Contains("no cherry-pick in progress", ContinueWorkflow.Refusal(status, new OperationStepRequest(Guid.Empty, 0, GitOperationKind.CherryPick)), StringComparison.Ordinal);
        Assert.Null(ContinueWorkflow.Refusal(status, new OperationStepRequest(Guid.Empty, 0, GitOperationKind.Rebase, Commit)));
    }

    [Theory]
    [InlineData(GitOperationKind.Rebase)]
    [InlineData(GitOperationKind.CherryPick)]
    [InlineData(GitOperationKind.Revert)]
    public async Task The_composer_points_to_the_bar(GitOperationKind kind)
    {
        await OpenAsync(Paused(kind));

        Assert.Equal("Continue from the bar above to commit this step.", CommitAvailability.Reason(_ui.H.Sessions.Current, "summary", isBusy: false));
        Assert.Equal("Continue from the bar above to commit this step.", CommitAvailability.Reason(_ui.H.Sessions.Current, "summary", isBusy: false, amending: true));
    }

    [Fact]
    public async Task The_palette_lists_continue_and_skip_while_one_is_paused()
    {
        await OpenAsync(Paused(GitOperationKind.CherryPick));

        var labels = PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace).Select(item => item.Label).ToList();

        Assert.Contains("Continue cherry-pick", labels);
        Assert.Contains("Skip this commit…", labels);
    }
}
