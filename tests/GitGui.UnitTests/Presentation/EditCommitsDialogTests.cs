using GitGui.App.ViewModels;
using GitGui.Application.Rebase;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The workflow and the plan editor, its preview, results and Cancel.</summary>
public sealed class EditCommitsDialogTests
{
    private readonly Ui _ui = new();

    private RebasePlanViewModel Edit => _ui.EditCommits;

    private FakeInteractiveRebase Fake => _ui.H.InteractiveRebase;

    private async Task OpenAsync(GitRepositoryStatus? status = null)
    {
        foreach (var letter in "abcd")
        {
            var id = FakeInteractiveRebase.Id($"add {letter}");
            _ui.H.Git.Details[id] = new GitCommitDetails(
                new GitCommitSummary(id, $"add {letter}", "Ada", DateTimeOffset.Now, ["parent"]), string.Empty,
                [new GitCommitFile($"{letter}.txt", null, GitFileState.Added) { Added = 1, Deleted = 0 }]);
        }

        await _ui.H.OpenAAsync();
        if (status is not null)
        {
            _ui.H.Git.Statuses[Harness.RepoA] = status;
            await _ui.H.Sessions.RefreshAsync();
        }
    }

    // Opens the editor; it waits on the dialog, so it is not awaited here.
    private async Task<(DialogViewModel Dialog, RebasePlanForm Form)> AskAsync(RebasePlanPreset? preset = null)
    {
        var previous = _ui.Overlay.Dialog;
        _ = Edit.ShowCommand.ExecuteAsync(preset);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: RebasePlanForm { IsLoading: false, Range: not null } } shown && !ReferenceEquals(shown, previous));
        var dialog = _ui.Overlay.Dialog!;
        return (dialog, (RebasePlanForm)dialog.Body!);
    }

    private static void Choose(DialogViewModel dialog, string result) =>
        dialog.Buttons.Single(button => button.Result == result).Command.Execute(null);

    private static bool CanChoose(DialogViewModel dialog, string result) =>
        dialog.Buttons.Single(button => button.Result == result).Command.CanExecute(null);

    private static RebasePlanRowViewModel Row(RebasePlanForm form, string subject) => form.Rows.Rows.Single(row => row.Subject == subject);

    [Fact]
    public async Task The_button_says_why_it_is_unavailable()
    {
        Assert.Equal("Open a repository first", Edit.Hint);

        await OpenAsync(Harness.Status() with { Branch = new GitRepositoryBranchStatus("(detached)", null, 0, 0) });

        await Ui.UntilAsync(() => Edit.Hint?.Contains("HEAD is detached", StringComparison.Ordinal) == true);
        Assert.False(Edit.ShowCommand.CanExecute(null));
        Assert.Equal(Edit.Hint, Edit.Tooltip);
    }

    [Fact]
    public async Task The_editor_opens_on_the_default_range_with_nothing_to_apply()
    {
        Fake.Default = FakeInteractiveRebase.Range("start", "add a", "add b", "add c", "add d") with { DefaultReason = "Since it forked from main" };
        await OpenAsync();

        var (dialog, form) = await AskAsync();

        Assert.Equal("Edit commits on main · 4 commits after start", dialog.Title);
        Assert.Equal(["add a", "add b", "add c", "add d"], form.Rows.Rows.Select(row => row.Subject));
        Assert.Equal("Since it forked from main", form.StartNote);
        Assert.Equal("The list ends at the first commit, which can't be rewritten", form.LimitNote);
        Assert.Equal("No changes to the plan", form.Check.Summary);
        Assert.False(CanChoose(dialog, DialogViewModel.Confirmed));
        Assert.Equal("git rebase -i --no-rebase-merges --no-update-refs --no-autosquash --no-autostash start", dialog.Command);
        Assert.Equal("add d", form.Selection.Row?.Subject);
        await Ui.UntilAsync(() => form.Selection.Files.Count == 1);
        Assert.Equal(new RebasePlanFileRow("A", "d.txt", "+1 −0"), form.Selection.Files[0]);
    }

    [Fact]
    public async Task Keys_and_moves_build_the_plan_that_runs()
    {
        await OpenAsync();
        var (dialog, form) = await AskAsync();

        form.Selection.Row = Row(form, "add c");
        form.SetActionCommand.Execute("D");
        form.Selection.Row = Row(form, "add d");
        form.MoveUpCommand.Execute(null);
        form.MoveUpCommand.Execute(null);
        form.SetActionCommand.Execute("R");
        form.Selection.EditorText = "Reworded d";
        await Ui.UntilAsync(() => !form.Check.IsLoading);

        Assert.Equal("4 commits → 3 · 1 reworded · 1 dropped", form.Check.Summary);
        Assert.Equal("New message for ddddddd", form.Selection.EditorLabel);
        Assert.True(CanChoose(dialog, DialogViewModel.Confirmed));
        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is not null);

        var plan = Fake.RunCalls.Single().Plan;
        Assert.Equal(["add a", "add d", "add b", "add c"], plan.Steps.Select(step => Fake.Default.Commits.Single(commit => commit.Id == step.CommitId).Subject));
        Assert.Equal([RebaseAction.Pick, RebaseAction.Reword, RebaseAction.Pick, RebaseAction.Drop], plan.Steps.Select(step => step.Action));
        Assert.Equal("Reworded d", plan.Steps[1].Message);
        Assert.Null(plan.Steps[0].Message);
        Assert.Equal("Rewrote main · 4 commits → 3", _ui.Overlay.Toast!.Message);
    }

    [Fact]
    public async Task A_squash_group_prefills_the_combined_message_until_it_is_edited()
    {
        await OpenAsync();
        var (_, form) = await AskAsync();

        Row(form, "add b").Action = RebaseAction.Squash;
        form.Selection.Row = Row(form, "add b");

        Assert.True(Row(form, "add b").IsFolded);
        Assert.Equal("Combined message of aaaaaaa and 1 folded commit", form.Selection.EditorLabel);
        Assert.Equal("add a\n\nbody of add a\n\nadd b\n\nbody of add b", form.Selection.EditorText);

        form.Selection.EditorText = "A and B";
        Row(form, "add c").Action = RebaseAction.Fixup;

        Assert.Equal("A and B", form.Selection.EditorText);
        Assert.Equal("A and B", form.Plan!.Steps[0].Message);
        Assert.Equal("4 commits → 2 · 2 squashed", form.Check.Summary);
    }

    [Fact]
    public async Task A_fixup_only_group_keeps_its_message_read_only()
    {
        await OpenAsync();
        var (_, form) = await AskAsync();

        Row(form, "add b").Action = RebaseAction.Fixup;
        form.Selection.Row = Row(form, "add b");

        Assert.False(form.Selection.IsEditable);
        Assert.Equal("Message of aaaaaaa (kept). Choose Reword to change it", form.Selection.EditorLabel);
        Assert.Null(form.Plan!.Steps[0].Message);
    }

    [Fact]
    public async Task Folding_the_first_row_is_a_problem_that_disables_apply()
    {
        await OpenAsync();
        var (dialog, form) = await AskAsync();

        Row(form, "add a").Action = RebaseAction.Squash;

        Assert.Equal("Nothing above to fold aaaaaaa into", form.Problem);
        Assert.False(CanChoose(dialog, DialogViewModel.Confirmed));
    }

    [Fact]
    public async Task The_preview_shows_the_first_conflict_and_the_pushed_warning()
    {
        Fake.Default = FakeInteractiveRebase.Range("start", "add a", "add b") with { Upstream = "origin/main" };
        Fake.Preview = new RebasePlanPreview(new RebaseStop(2, new RebaseCommit(FakeInteractiveRebase.Id("add a"), "add a"), ["f.txt"]), null) { Rewritten = 2, Pushed = 1 };
        await OpenAsync();
        var (dialog, form) = await AskAsync();

        form.Selection.Row = Row(form, "add b");
        form.MoveUpCommand.Execute(null);
        await Ui.UntilAsync(() => form.Check.Preview is not null);

        Assert.Equal("Stops at step 2 of 2 (add a) with conflicts in 1 file", form.Check.ConflictLine);
        Assert.Equal(["f.txt"], form.Check.ConflictPaths);
        Assert.StartsWith("1 of these commits is already on origin/main.", form.Check.PushedCallout?.Text, StringComparison.Ordinal);
        Assert.Equal(DialogTone.Warning, dialog.Tone);
    }

    [Fact]
    public async Task A_preset_widens_the_range_to_reach_an_older_commit_and_sets_its_action()
    {
        Fake.Default = FakeInteractiveRebase.Range("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "add c", "add d") with
        {
            Starts = [FakeInteractiveRebase.Commit("add c", DateTimeOffset.Now), FakeInteractiveRebase.Commit("add b", DateTimeOffset.Now), FakeInteractiveRebase.Commit("add a", DateTimeOffset.Now)]
        };
        Fake.Ranges[FakeInteractiveRebase.Id("add a")] = FakeInteractiveRebase.Range(FakeInteractiveRebase.Id("add a"), "add b", "add c", "add d");
        await OpenAsync();

        var (_, form) = await AskAsync(new RebasePlanPreset(FakeInteractiveRebase.Id("add b"), RebaseAction.Reword));

        Assert.Equal(["add b", "add c", "add d"], form.Rows.Rows.Select(row => row.Subject));
        Assert.Equal(RebaseAction.Reword, Row(form, "add b").Action);
        Assert.Same(Row(form, "add b"), form.Selection.Row);
    }

    [Fact]
    public async Task Cancel_with_an_edited_plan_asks_and_keep_editing_returns_to_it()
    {
        await OpenAsync();
        var (dialog, form) = await AskAsync();
        Row(form, "add a").Action = RebaseAction.Drop;

        Choose(dialog, "cancel");
        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Title == "Discard this plan?");
        Choose(_ui.Overlay.Dialog!, "cancel");
        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Body is RebasePlanForm);

        Assert.Same(form, _ui.Overlay.Dialog!.Body);
        Assert.Equal(RebaseAction.Drop, Row(form, "add a").Action);
        Choose(_ui.Overlay.Dialog!, "cancel");
        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Title == "Discard this plan?");
        Choose(_ui.Overlay.Dialog!, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is null);
        Assert.Empty(Fake.RunCalls);
    }

    [Fact]
    public async Task A_moved_branch_is_refused_before_anything_runs()
    {
        await OpenAsync(Harness.Status() with { Branch = new GitRepositoryBranchStatus("main", null, 0, 0) { HeadId = "moved" } });
        var (dialog, form) = await AskAsync();
        Row(form, "add a").Action = RebaseAction.Drop;

        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is not null);

        Assert.Contains("main moved since the plan was read", _ui.Overlay.Toast!.Message, StringComparison.Ordinal);
        Assert.Empty(Fake.RunCalls);
    }

    [Fact]
    public async Task Rewriting_pushed_commits_offers_force_push_and_an_edit_stop_says_what_to_do()
    {
        await OpenAsync(Harness.Status() with { Branch = new GitRepositoryBranchStatus("main", "origin/main", 1, 0) });
        Fake.Result = new RebaseResult(RebaseOutcome.Replayed, 4, 4, []) { RewroteUpstreamCommits = true };
        var (dialog, form) = await AskAsync();
        Row(form, "add a").Action = RebaseAction.Drop;
        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is not null);

        Assert.Equal("Force push…", _ui.Overlay.Toast!.Action?.Label);

        var stop = new RebaseResult(RebaseOutcome.EditStopped, 2, 4, []);
        Assert.Equal("Stopped to edit at step 2 of 4", InteractiveRebaseWorkflow.Message(stop, new RebasePlanIntent(Guid.Empty, 0, form.Plan!, false, "main")));
        Assert.Contains("Continue from the bar above to add them to this commit", RebaseMessages.Warnings(stop).Single(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_bar_and_composer_name_an_edit_stop_and_the_plans_steps()
    {
        var status = Harness.Status() with { InProgressOperation = GitOperationKind.Rebase };
        var edit = new GitOperationProgress(GitOperationKind.Rebase) { Step = 2, Total = 4, CurrentCommitId = new string('b', 40), CurrentAction = RebaseAction.Edit, StoppedToEdit = true };
        var reword = edit with { StoppedToEdit = false, CurrentAction = RebaseAction.Reword };

        Assert.Equal("step 2 of 4 · stopped to edit bbbbbbb", OperationBarText.Detail(status, edit));
        Assert.Equal("Change files and stage them, then Continue to add them to this commit.", OperationBarText.Hint(status, edit));
        Assert.Equal("step 2 of 4 · rewording bbbbbbb", OperationBarText.Detail(status, reword));
        Assert.Equal("squashing bbbbbbb", OperationBarText.StepAction(edit with { StoppedToEdit = false, CurrentAction = RebaseAction.Squash }));
        Assert.Null(OperationBarText.StepAction(edit with { StoppedToEdit = false, CurrentAction = RebaseAction.Pick }));
    }
}
