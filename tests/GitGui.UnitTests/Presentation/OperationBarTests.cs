using GitGui.App.ViewModels;
using GitGui.Application.Merge;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The operation bar, its abort confirmation, the abort workflow and the palette command.</summary>
public sealed class OperationBarTests
{
    private const string Head = "b81d07e0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6";
    private readonly Ui _ui = new();

    private OperationBarViewModel Bar => _ui.Operation;

    private static GitFileStatus Conflict(string path) =>
        Harness.File(path, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true);

    private static GitRepositoryStatus Merging(bool autostash = false, params GitFileStatus[] files) => Harness.Status(files) with
    {
        Branch = new GitRepositoryBranchStatus("main", null, 0, 0) { HeadId = Head },
        InProgressOperation = GitOperationKind.Merge,
        Operation = new GitOperationProgress(GitOperationKind.Merge) { Source = "feature", HasAutostash = autostash }
    };

    private static GitRepositoryStatus Rebasing() => Harness.Status(Conflict("a.txt")) with
    {
        Branch = new GitRepositoryBranchStatus("(detached)", null, 0, 0),
        InProgressOperation = GitOperationKind.Rebase,
        Operation = new GitOperationProgress(GitOperationKind.Rebase) { Branch = "feature", Onto = "main", Step = 3, Total = 7, OriginalHead = "c04e1f90d1e2" }
    };

    private async Task OpenAsync(GitRepositoryStatus status)
    {
        _ui.H.Git.AddRepository(Harness.RepoA, status);
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        await Ui.UntilAsync(() => Bar.IsVisible == status.InProgressOperation is not GitOperationKind.None);
    }

    [Fact]
    public async Task Nothing_in_progress_hides_the_bar_and_the_palette_command()
    {
        await OpenAsync(Harness.Status());

        Assert.False(Bar.IsVisible);
        Assert.False(Bar.AbortCommand.CanExecute(null));
        Assert.DoesNotContain(PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace), item => item.Label.StartsWith("Abort", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_merge_says_what_is_merged_and_how_many_conflicts_are_left()
    {
        await OpenAsync(Merging(false, Conflict("a.txt"), Conflict("b.txt")));

        Assert.True(Bar.IsMerge);
        Assert.Equal("Merging feature into main", Bar.Title);
        Assert.Equal("2 conflicts left", Bar.Detail);
        Assert.Equal("Abort merge…", Bar.AbortLabel);
        Assert.Contains(PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace), item => item.Label == "Abort merge…");

        _ui.H.Git.Statuses[Harness.RepoA] = Merging();
        await _ui.H.Sessions.RefreshAsync();
        await Ui.UntilAsync(() => Bar.Detail == "all conflicts resolved");
    }

    [Fact]
    public async Task A_rebase_started_in_a_terminal_shows_its_step_and_how_to_go_on()
    {
        await OpenAsync(Rebasing());

        Assert.True(Bar.IsRebase);
        Assert.Equal("Rebasing feature onto main", Bar.Title);
        Assert.Equal("step 3 of 7 · 1 conflict left", Bar.Detail);
        Assert.Equal("Resolve each conflict below, then Mark resolved.", Bar.Hint); // Continue is in the bar
        Assert.True(Bar.Steps.IsVisible);
        Assert.Equal("Resolve 1 conflict first", Bar.Steps.ContinueHint);
    }

    [Fact]
    public async Task The_abort_confirmation_names_what_is_lost_and_the_command()
    {
        await OpenAsync(Merging(autostash: true));

        var dialog = Bar.AbortDialog(_ui.H.Sessions.Current!.Status, Bar.Operation!);

        Assert.Equal("Abort the merge of feature?", dialog.Title);
        Assert.Equal(DialogTone.Warning, dialog.Tone);
        Assert.Equal("git merge --abort", dialog.Command);
        Assert.StartsWith("main goes back to b81d07e. Conflict resolutions", dialog.Callouts[0].Text);
        Assert.Contains("will be put back", dialog.Callouts[1].Text);
        Assert.Equal(["Cancel", "Abort merge"], dialog.Buttons.Select(button => button.Label));
        Assert.True(dialog.Buttons[1].IsDanger);

        var rebase = Bar.AbortDialog(Rebasing(), Rebasing().Operation!);
        Assert.StartsWith("feature goes back to c04e1f9, where it was before the rebase.", rebase.Callouts[0].Text);
    }

    [Fact]
    public async Task Confirming_aborts_and_the_bar_goes_away()
    {
        await OpenAsync(Merging());
        _ui.H.Merge.Aborted = _ => _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status() with { Branch = new GitRepositoryBranchStatus("main", null, 0, 0) { HeadId = Head } };

        _ = Bar.AbortCommand.ExecuteAsync(null);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.Execute(null);
        await Ui.UntilAsync(() => !Bar.IsVisible);

        Assert.Equal(GitOperationKind.Merge, Assert.Single(_ui.H.Merge.AbortCalls));
        Assert.Equal("Merge aborted · main is back at b81d07e", _ui.State.Message);
    }

    [Fact]
    public async Task Cancelling_aborts_nothing()
    {
        await OpenAsync(Merging());

        _ = Bar.AbortCommand.ExecuteAsync(null);
        _ui.Overlay.Dialog!.Buttons.Single(button => button.Result == "cancel").Command.Execute(null);
        await Ui.UntilAsync(() => Bar.AbortCommand.CanExecute(null));

        Assert.Empty(_ui.H.Merge.AbortCalls);
        Assert.True(Bar.IsVisible);
    }

    [Fact]
    public async Task The_workflow_refuses_when_that_operation_is_no_longer_in_progress()
    {
        await OpenAsync(Harness.Status());
        var snapshot = _ui.H.Sessions.Current!;

        var outcome = await _ui.H.Aborts.AbortAsync(new AbortRequest(snapshot.Session.Id, snapshot.Revision, GitOperationKind.Rebase));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal("There is no rebase in progress any more. Nothing was changed.", outcome.Message);
        Assert.Empty(_ui.H.Merge.AbortCalls);
    }

    [Theory]
    [InlineData(GitOperationKind.Rebase, "Rebase aborted · feature is back at c04e1f9")]
    [InlineData(GitOperationKind.CherryPick, "Cherry-pick aborted · main is back at b81d07e")]
    public void Abort_messages_say_where_the_branch_went_back_to(GitOperationKind kind, string expected)
    {
        var status = kind == GitOperationKind.Rebase
            ? Rebasing()
            : Merging() with { InProgressOperation = kind, Operation = new GitOperationProgress(kind) { Source = "a1b2c3d" } };

        Assert.Equal(expected, AbortWorkflow.Message(status));
        Assert.EndsWith("your stashed changes were put back", AbortWorkflow.Message(Merging(autostash: true)));
    }
}
