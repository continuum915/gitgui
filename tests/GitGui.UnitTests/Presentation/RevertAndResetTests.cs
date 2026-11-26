using GitGui.App.ViewModels;
using GitGui.Application.CommitActions;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Revert… and Reset… from History's rows and the palette, their dialogs, toasts and Undo.</summary>
public sealed class RevertAndResetTests
{
    private const string Head = FakeCommitActions.Head;
    private static readonly string Older = "91ac4d20" + new string('0', 32);
    private static readonly string Merge = "5e7720b0" + new string('0', 32);
    private static readonly string Added = "b2c3d4e5" + new string('0', 32);
    private static readonly string UpstreamTip = "7b19e2a0" + new string('0', 32);
    private readonly Ui _ui = new();

    private FakeCommitActions Actions => _ui.H.CommitActions;

    private HistoryCommitActions Menu => _ui.History.CommitActions!;

    private static GitRepositoryStatus At(string head, string? upstream = null, int ahead = 0, params GitFileStatus[] files) => Harness.Status(files) with
    {
        Branch = new GitRepositoryBranchStatus("main", upstream, ahead, 0) { HeadId = head }
    };

    private static GitCommitSummary Commit(string id, string subject, params string[] parents) => new(id, subject, "Mara Okafor", DateTimeOffset.Now.AddHours(-2), parents);

    private async Task OpenAsync(GitRepositoryStatus? status = null)
    {
        _ui.H.Git.Log.AddRange([Commit(Head, "Validate daily transfer limit", Older), Commit(Older, "Introduce options", Merge), Commit(Merge, "Merge branch 'fix/rounding'", "a1", "b2")]);
        _ui.H.Git.Details[Older] = new GitCommitDetails(_ui.H.Git.Log[1], string.Empty, [new GitCommitFile("src/Options.cs", null, GitFileState.Added) { Added = 14, Deleted = 0 }]);
        _ui.H.Git.Details[Merge] = new GitCommitDetails(_ui.H.Git.Log[2], string.Empty, [new GitCommitFile("src/Round.cs", null, GitFileState.Modified) { Added = 3, Deleted = 1 }]);
        _ui.H.Git.Branches.Add(new GitBranch("origin/main", "refs/remotes/origin/main", UpstreamTip) { IsRemote = true, Remote = "origin" });
        await _ui.H.OpenAAsync();
        _ui.H.Git.Statuses[Harness.RepoA] = status ?? At(Head);
        await _ui.H.Sessions.RefreshAsync();
        _ui.Workspace.ShowHistoryCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.History.Commits.Count == 3);
    }

    private async Task<(DialogViewModel Dialog, T Form)> AskAsync<T>(Action open)
    {
        open();
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: T });
        return (_ui.Overlay.Dialog!, (T)_ui.Overlay.Dialog!.Body!);
    }

    private Task<(DialogViewModel Dialog, RevertForm Form)> RevertAsync(int row)
    {
        _ui.History.SelectedCommit = _ui.History.Commits[row];
        return AskAsync<RevertForm>(() => Menu.RevertCommand.Execute(null));
    }

    private Task<(DialogViewModel Dialog, ResetForm Form)> ResetAsync(int row)
    {
        _ui.History.SelectedCommit = _ui.History.Commits[row];
        return AskAsync<ResetForm>(() => Menu.ResetCommand.Execute(null));
    }

    private async Task ConfirmAsync(DialogViewModel dialog)
    {
        dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.Execute(null);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is not null);
    }

    private IEnumerable<PaletteItem> Palette() => PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace);

    [Fact]
    public async Task The_menu_and_palette_are_dimmed_with_the_shared_reasons_and_reset_on_head_says_where_it_is()
    {
        Assert.Equal("Open a repository first", Menu.RevertReason(null));

        await OpenAsync(At(Head) with { InProgressOperation = GitOperationKind.Merge });
        _ui.History.SelectedCommit = _ui.History.Commits[1];
        await Ui.UntilAsync(() => Menu.RevertReason(_ui.History.SelectedCommit) is not null);
        Assert.StartsWith("A merge is in progress. Finish it, or abort it from the bar above, before reverting.", Menu.RevertTooltip, StringComparison.Ordinal);
        Assert.StartsWith("A merge is in progress", Menu.ResetTooltip, StringComparison.Ordinal);
        Assert.False(Menu.RevertCommand.CanExecute(null));
        Assert.False(Menu.ResetCommand.CanExecute(null));
        var revert = Palette().Single(item => item.Label == $"Revert {Older[..7]}…");
        Assert.Equal(Menu.RevertReason(_ui.History.SelectedCommit), revert.Reason!());

        _ui.H.Git.Statuses[Harness.RepoA] = At(Head);
        await _ui.H.Sessions.RefreshAsync();
        await Ui.UntilAsync(() => Menu.ResetCommand.CanExecute(null));
        _ui.History.SelectedCommit = _ui.History.Commits[0];
        Assert.Equal("This is where main already is", Menu.ResetTooltip);
        Assert.False(Menu.ResetCommand.CanExecute(null));
        Assert.True(Menu.RevertCommand.CanExecute(null));
        Assert.Equal("Reset main to here…", Menu.ResetLabel);
        Assert.Contains(Palette(), item => item.Label == $"Reset main to {Head[..7]}…" && item.Reason!() == "This is where main already is");

        Assert.Equal("This branch has no commits yet, so there is nothing to reset.",
            ResetWorkflow.Refusal(At(Head) with { Branch = new GitRepositoryBranchStatus("main", null, 0, 0, IsUnborn: true) }));
        Assert.Equal("Resolve the conflicts before reverting.", RevertWorkflow.Refusal(At(Head) with { HasConflicts = true }));
    }

    [Fact]
    public async Task Reverting_a_commit_confirms_with_its_files_and_toasts_the_new_commit()
    {
        await OpenAsync();
        Actions.Reverted = _ => _ui.H.Git.Statuses[Harness.RepoA] = At(Added);

        var (dialog, form) = await RevertAsync(1);

        Assert.Equal("Revert 91ac4d2 Reverted subject?", dialog.Title);
        Assert.Equal(DialogTone.Info, dialog.Tone);
        Assert.Equal("Adds a new commit to main that undoes this commit's changes. The original stays in history.", form.Explanation);
        Assert.Null(form.MergeLine);
        Assert.Equal("src/Options.cs", Assert.Single(form.Files).Path);
        Assert.Equal("No conflicts expected", form.CheckLine);
        Assert.Equal("git revert --no-edit 91ac4d2", dialog.Command);
        Assert.Equal(["Cancel", "Revert"], dialog.Buttons.Select(button => button.Label));

        await ConfirmAsync(dialog);

        Assert.Equal("Reverted 91ac4d2 · added b2c3d4e", _ui.Overlay.Toast!.Message);
        var request = Assert.Single(Actions.RevertCalls);
        Assert.Equal(Older, request.CommitId);
        Assert.Null(request.Mainline);
        Assert.False(request.ClearLeftover);
    }

    [Fact]
    public async Task Reverting_a_merge_uses_the_first_parent_and_a_conflict_opens_the_editor()
    {
        await OpenAsync(At(Head, files: [Harness.Modified("notes.txt")]));
        Actions.RevertPreview = id => new RevertPreview(new RebaseCommit(id, "Merge branch 'fix/rounding'"), Head, true, true)
        {
            MergedName = "fix/rounding",
            StopsAt = new RebaseStop(1, new RebaseCommit(id, "Merge"), ["src/Round.cs"])
        };
        Actions.RevertResult = new RebaseResult(RebaseOutcome.Stopped, 1, 1, ["src/Round.cs"]);
        Actions.Reverted = _ => _ui.H.Git.Statuses[Harness.RepoA] = At(Head, files: [Harness.File("src/Round.cs", GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true)])
            with { HasConflicts = true, InProgressOperation = GitOperationKind.Revert };

        var (dialog, form) = await RevertAsync(2);

        Assert.Equal("Undo the merge of fix/rounding into main", form.MergeLine);
        Assert.Equal("Merging that branch again later won't bring these changes back unless you revert this revert.", form.MergeNote!.Text);
        Assert.Equal("git revert --no-edit -m 1 5e7720b", dialog.Command);
        Assert.Equal(DialogTone.Warning, dialog.Tone);
        Assert.Equal("Reverting conflicts in 1 file. You resolve them in the conflict editor, then Continue.", form.CheckLine);
        Assert.Equal(["src/Round.cs"], form.ConflictPaths);
        Assert.NotNull(form.LeftoverCallout);
        Assert.NotNull(form.DirtyNote);

        await ConfirmAsync(dialog);

        Assert.Equal("Revert stopped · 1 file has conflicts", _ui.Overlay.Toast!.Message);
        var request = Assert.Single(Actions.RevertCalls);
        Assert.Equal(1, request.Mainline);
        Assert.True(request.ClearLeftover);
        await Ui.UntilAsync(() => _ui.Workspace.IsChanges && _ui.Changes.SelectedWorking?.Path == "src/Round.cs");
    }

    [Fact]
    public async Task A_revert_after_head_moved_changes_nothing()
    {
        await OpenAsync(At("0123456789abcdef0123456789abcdef01234567"));
        Actions.RevertPreview = id => new RevertPreview(new RebaseCommit(id, "x"), Head, false, false);
        var (dialog, _) = await RevertAsync(1);

        await ConfirmAsync(dialog);

        Assert.Contains("main moved since the commit was read. Nothing was changed; open Revert again.", _ui.Overlay.Toast!.Message, StringComparison.Ordinal);
        Assert.Empty(Actions.RevertCalls);
        Assert.Equal("Revert of a1b2c3d stopped · main no longer has its changes, so there is nothing to undo",
            RevertWorkflow.Message(new RebaseResult(RebaseOutcome.Empty, 1, 1, []), "a1b2c3d", "main"));
    }

    [Fact]
    public async Task The_reset_dialog_preselects_mixed_and_hard_switches_to_the_danger_form()
    {
        await OpenAsync(At(Head, "origin/main", 1));
        Actions.ResetPreview = target => new ResetPreview(Head, target, [new RebaseCommit(Head, "Validate daily transfer limit")])
        {
            LeavingCount = 1,
            Unique = 1,
            Pushed = 1,
            Upstream = "origin/main",
            LostPaths = ["a.txt", "b.txt"],
            OverwrittenUntracked = ["new.txt"]
        };

        var (dialog, form) = await ResetAsync(1);

        Assert.Equal("Reset main to 91ac4d2 Introduce options", dialog.Title);
        Assert.True(form.IsMixed);
        Assert.Equal("1 commit leaves main", form.LeavingTitle);
        Assert.Equal("1 of these is on no other branch. Afterwards only the reflog has it (git reflog).", form.UniqueLine);
        Assert.StartsWith("1 of these commits is already on origin/main. origin/main keeps them; Pull would bring them back.", form.PushedCallout!.Text, StringComparison.Ordinal);
        Assert.Equal(DialogTone.Warning, dialog.Tone);
        Assert.Equal("git reset --mixed 91ac4d2", dialog.Command);
        Assert.Equal(["Cancel", "Reset"], dialog.Buttons.Select(button => button.Label));
        Assert.Null(form.LossCallout);
        Assert.False(form.CanBackUp);

        form.IsHard = true;

        Assert.Equal(DialogTone.Danger, dialog.Tone);
        Assert.Equal("This discards the leaving commits' changes and your uncommitted changes in 2 files.", form.LossCallout!.Text);
        Assert.Equal(CalloutKind.Danger, form.LossCallout.Kind);
        Assert.Equal("1 untracked file will be replaced by 91ac4d2's version", form.OverwrittenLine);
        Assert.True(form.CanBackUp);
        Assert.True(form.BackUp);
        Assert.Equal("git stash store -m \"GitGui backup before reset to 91ac4d2\" $(git stash create)\ngit reset --hard 91ac4d2", dialog.Command);
        var action = dialog.Buttons.Last();
        Assert.Equal("Reset and discard", action.Label);
        Assert.True(action.IsDanger);

        form.BackUp = false;
        Assert.Equal("git reset --hard 91ac4d2", dialog.Command);
        Assert.False(form.Request.BackUp);
        form.IsSoft = true;
        Assert.Equal("git reset --soft 91ac4d2", dialog.Command);
        Assert.Equal("Reset", dialog.Buttons.Last().Label);
    }

    [Fact]
    public async Task A_mixed_reset_toasts_with_undo_and_force_push_and_history_selects_the_target()
    {
        await OpenAsync(At(Head, "origin/main", 1));
        Actions.ResetPreview = target => new ResetPreview(Head, target, [new RebaseCommit(Head, "Validate")]) { LeavingCount = 1, Pushed = 1, Upstream = "origin/main" };
        Actions.Moved = (_, head) =>
        {
            _ui.H.Git.Statuses[Harness.RepoA] = At(head, "origin/main", 1);
            var log = _ui.H.Git.Log.SkipWhile(commit => commit.Id != head).ToList();
            _ui.H.Git.Log.Clear();
            _ui.H.Git.Log.AddRange(log.Count > 0 ? log : [Commit(Head, "Validate daily transfer limit", Older), Commit(Older, "Introduce options", Merge)]);
        };
        var (dialog, _) = await ResetAsync(1);

        await ConfirmAsync(dialog);

        var toast = _ui.Overlay.Toast!;
        Assert.Equal("Reset main to 91ac4d2 · 1 commit left the branch", toast.Message);
        Assert.Equal("Undo", toast.Action?.Label);
        Assert.Equal("Force push…", toast.SecondAction?.Label);
        Assert.Equal(new ResetRequest(Older, ResetMode.Mixed, false), Assert.Single(Actions.ResetCalls));
        await Ui.UntilAsync(() => _ui.History.SelectedCommit?.Summary.Id == Older);

        _ui.Overlay.RunToastActionCommand.Execute(toast.Action);
        await Ui.UntilAsync(() => Actions.UndoCalls.Count == 1 && _ui.Overlay.Toast?.Message.StartsWith("Undid", StringComparison.Ordinal) == true);
        Assert.Equal("Undid the reset · main is back at 3f2a91c", _ui.Overlay.Toast!.Message);
        await Ui.UntilAsync(() => _ui.History.SelectedCommit?.Summary.Id == Head);
    }

    [Fact]
    public async Task A_hard_reset_names_the_backup_stash_and_offers_no_undo()
    {
        await OpenAsync(At(Head, files: [Harness.Modified("a.txt")]));
        Actions.ResetPreview = target => new ResetPreview(Head, target, [new RebaseCommit(Head, "Validate")]) { LeavingCount = 1, LostPaths = ["a.txt"] };
        Actions.ResetResult = new ResetResult(Head, "stash@{0}");
        Actions.Moved = (_, head) => _ui.H.Git.Statuses[Harness.RepoA] = At(head);
        var (dialog, form) = await ResetAsync(1);
        form.IsHard = true;

        await ConfirmAsync(dialog);

        Assert.Equal("Reset main to 91ac4d2 · 1 commit left the branch · it was at 3f2a91c · your changes are in stash@{0}", _ui.Overlay.Toast!.Message);
        Assert.Null(_ui.Overlay.Toast.Action);
        Assert.Equal(new ResetRequest(Older, ResetMode.Hard, true), Assert.Single(Actions.ResetCalls));
        Assert.True(new GitStash(0, "s", CommitActionCommand.ResetBackupMessage(Older), [], DateTimeOffset.Now).IsBackup);
    }

    [Fact]
    public async Task The_palette_resets_to_the_upstream_when_it_points_elsewhere()
    {
        await OpenAsync(At(Head, "origin/main", 0) with { Branch = new GitRepositoryBranchStatus("main", "origin/main", 0, 2) { HeadId = Head } });
        Actions.ResetPreview = target => new ResetPreview(Head, target, []) { Forward = 2 };

        var row = Palette().Single(item => item.RecentKey == "Reset to the upstream…");
        Assert.Equal("Reset main to origin/main…", row.Label);
        Assert.Null(row.Reason!());
        var (dialog, form) = await AskAsync<ResetForm>(() => row.Command.Execute(null));

        Assert.Equal("Reset main to origin/main", dialog.Title);
        Assert.Equal(UpstreamTip, form.Preview.TargetId);
        Assert.Null(form.LeavingTitle);
        Assert.Equal("main moves forward 2 commits", form.ForwardLine);
        Assert.NotNull(form.ForwardNote);
        form.IsHard = true;
        Assert.Null(form.ForwardNote);
        Assert.Equal("Your files will match 7b19e2a. You have no uncommitted changes to lose.", form.LossCallout!.Text);

        Actions.Moved = (_, head) => _ui.H.Git.Statuses[Harness.RepoA] = At(head, "origin/main", 0);
        await ConfirmAsync(dialog);
        Assert.Equal("Reset main to origin/main · moved forward 2 commits · it was at 3f2a91c", _ui.Overlay.Toast!.Message);
        Assert.DoesNotContain(Palette(), item => item.RecentKey == "Reset to the upstream…"); // now at the upstream
    }

    [Fact]
    public async Task A_detached_head_is_moved_and_a_moved_head_refuses_the_reset()
    {
        await OpenAsync(Harness.Status() with { Branch = new GitRepositoryBranchStatus("(detached)", null, 0, 0) { HeadId = Head } });
        Assert.Equal("Reset HEAD to here…", Menu.ResetLabel);
        var (dialog, _) = await ResetAsync(1);
        Assert.Equal("Move detached HEAD to 91ac4d2", dialog.Title);

        _ui.Overlay.Dialog!.Close(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is null && _ui.Reset.ShowCommand.CanExecute(new ResetTarget(Older, "91ac4d2"))); // the first run has ended
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status() with { Branch = new GitRepositoryBranchStatus("main", null, 0, 0) { HeadId = Head } };
        await _ui.H.Sessions.RefreshAsync();
        Actions.ResetPreview = target => new ResetPreview("0123456789abcdef0123456789abcdef01234567", target, []);
        (dialog, _) = await ResetAsync(1);
        await ConfirmAsync(dialog);

        Assert.Contains("main moved since the reset was previewed. Nothing was changed; open Reset again.", _ui.Overlay.Toast!.Message, StringComparison.Ordinal);
        Assert.Empty(Actions.ResetCalls);
    }
}
