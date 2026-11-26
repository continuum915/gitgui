using GitGui.App.ViewModels;
using GitGui.Application.Merge;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The merge dialog, its preview and modes, the remembered mode, and the diverged-pull action.</summary>
public sealed class MergeDialogTests
{
    private const string Feature = "refs/heads/feature";
    private const string Upstream = "refs/remotes/origin/main";
    private readonly Ui _ui = new();

    private MergeViewModel Merge => _ui.Merge;

    private async Task OpenAsync(GitRepositoryStatus? status = null)
    {
        _ui.H.Git.Branches.AddRange([
            new GitBranch("main", "refs/heads/main", "a") { IsCurrent = true, Upstream = "origin/main" },
            new GitBranch("feature", Feature, "b"),
            new GitBranch("origin/main", Upstream, "c") { IsRemote = true, Remote = "origin" }]);
        await _ui.H.OpenAAsync();
        if (status is not null)
        {
            _ui.H.Git.Statuses[Harness.RepoA] = status;
            await _ui.H.Sessions.RefreshAsync();
        }
    }

    // Starts the merge; it waits on the dialog, so it is not awaited here.
    private async Task<(DialogViewModel Dialog, MergeForm Form)> AskAsync(string? source = null)
    {
        var previous = _ui.Overlay.Dialog;
        _ = Merge.ShowCommand.ExecuteAsync(source);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: MergeForm { IsLoading: false } } shown && !ReferenceEquals(shown, previous));
        var dialog = _ui.Overlay.Dialog!;
        return (dialog, (MergeForm)dialog.Body!);
    }

    private static void Choose(DialogViewModel dialog, string result) =>
        dialog.Buttons.Single(button => button.Result == result).Command.Execute(null);

    private static GitRepositoryStatus Behind(int behind, int ahead = 0) =>
        Harness.Status() with { Branch = new GitRepositoryBranchStatus("main", "origin/main", ahead, behind) };

    [Fact]
    public async Task The_button_says_why_it_is_unavailable()
    {
        Assert.Equal("Open a repository first", Merge.Hint);

        await OpenAsync(Harness.Status() with { InProgressOperation = GitOperationKind.Rebase });

        await Ui.UntilAsync(() => Merge.Hint?.Contains("A rebase is in progress", StringComparison.Ordinal) == true);
        Assert.False(Merge.ShowCommand.CanExecute(null));
        Assert.Equal(Merge.Hint, Merge.Tooltip);
    }

    [Fact]
    public async Task A_branch_behind_its_upstream_preselects_it_first_and_previews_it()
    {
        await OpenAsync(Behind(3));

        var (dialog, form) = await AskAsync();

        Assert.Equal(["origin/main", "feature"], form.Options.Select(option => option.Name));
        Assert.Equal("upstream · 3 new commits", form.Options[0].Detail);
        Assert.Equal("Merge origin/main into main", dialog.Title);
        Assert.Equal("Clean merge · 2 commits, creates a merge commit", form.PreviewLine);
        Assert.Equal("git merge --ff --no-autostash --no-edit -- origin/main", dialog.Command);
        Assert.True(form.CanSubmit);
    }

    [Fact]
    public async Task Without_a_preselection_nothing_is_chosen_until_the_filter_matches()
    {
        await OpenAsync();
        var (dialog, form) = await AskAsync();
        Assert.Null(form.Selected);
        Assert.Equal("Merge into main", dialog.Title);
        Assert.False(form.CanSubmit);

        form.Filter = "feat";
        await Ui.UntilAsync(() => form is { IsLoading: false, Preview: not null });

        Assert.Equal("feature", form.Selected!.Name);
        Assert.Equal("Merge feature into main", dialog.Title);
    }

    [Fact]
    public async Task Conflicts_make_the_dialog_a_warning_and_list_the_files()
    {
        await OpenAsync();
        _ui.H.Merge.Previews[Feature] = FakeMerge.Make(Feature, MergePreviewKind.Conflicts, 4, "a.txt", "b.txt");

        var (dialog, form) = await AskAsync(Feature);

        Assert.Equal("Conflicts in 2 files · 4 commits", form.PreviewLine);
        Assert.Equal(["a.txt", "b.txt"], form.ConflictPaths);
        Assert.Equal(DialogTone.Warning, dialog.Tone);
        Assert.True(form.CanSubmit); // warn, don't restrict
    }

    [Fact]
    public async Task Modes_change_the_line_the_alert_and_the_command()
    {
        await OpenAsync();
        _ui.H.Merge.Previews[Feature] = FakeMerge.Make(Feature, MergePreviewKind.FastForward, 1);
        var (dialog, form) = await AskAsync(Feature);
        Assert.Equal("Fast-forward · 1 commit", form.PreviewLine);

        form.Modes.Single(choice => choice.Mode == MergeMode.NoFastForward).IsSelected = true;
        form.Modes.Single(choice => choice.Mode == MergeMode.Default).IsSelected = false;
        Assert.Equal("Merge commit · 1 commit (a fast-forward was possible)", form.PreviewLine);
        Assert.Equal("git merge --no-ff --no-autostash --no-edit -- feature", dialog.Command);

        _ui.H.Merge.Previews[Feature] = FakeMerge.Make(Feature);
        Choose(dialog, "cancel");
        await Ui.UntilAsync(() => Merge.ShowCommand.CanExecute(null));
        var (_, diverged) = await AskAsync(Feature);
        diverged.Modes.Single(choice => choice.Mode == MergeMode.FastForwardOnly).IsSelected = true;
        diverged.Modes.Single(choice => choice.Mode == MergeMode.Default).IsSelected = false;
        Assert.Contains("Git will refuse", diverged.Alert);
        Assert.True(diverged.CanSubmit);
    }

    [Fact]
    public async Task Up_to_date_cannot_be_merged_and_a_refusing_state_is_shown()
    {
        await OpenAsync();
        _ui.H.Merge.Previews[Feature] = FakeMerge.Make(Feature, MergePreviewKind.UpToDate, 0);

        var (_, form) = await AskAsync(Feature);

        Assert.Equal("Already up to date: main contains feature.", form.PreviewLine);
        Assert.False(form.CanSubmit);
    }

    [Fact]
    public async Task Uncommitted_changes_offer_autostash_ticked_and_untick_shows_the_note()
    {
        await OpenAsync(Harness.Status(Harness.Modified("a.txt")));

        var (dialog, form) = await AskAsync(Feature);

        Assert.True(form.ShowsAutostash);
        Assert.False(form.ShowsDirtyNote);
        Assert.Equal("git merge --ff --autostash --no-edit -- feature", dialog.Command);
        form.AutoStash = false;
        Assert.True(form.ShowsDirtyNote);
        Assert.Equal("git merge --ff --no-autostash --no-edit -- feature", form.Command);
    }

    [Fact]
    public async Task Merging_runs_the_request_remembers_a_new_mode_and_reports()
    {
        await OpenAsync();
        var (dialog, form) = await AskAsync(Feature);
        form.Modes.Single(choice => choice.Mode == MergeMode.Squash).IsSelected = true;
        form.Modes.Single(choice => choice.Mode == MergeMode.Default).IsSelected = false;
        _ui.H.Merge.Result = new MergeResult(MergeOutcome.Squashed, []);
        MergeRun? merged = null;
        Merge.Merged += (_, run) => merged = run;

        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => merged is not null);

        Assert.Equal(new MergeRequest(Feature, MergeMode.Squash, false), Assert.Single(_ui.H.Merge.MergeCalls));
        Assert.Equal(MergeMode.Squash, _ui.H.Git.SavedStates.Last().MergeMode);
        Assert.StartsWith("Squashed feature", _ui.State.Message);

        var (_, again) = await AskAsync(Feature);
        Assert.Equal(MergeMode.Squash, again.Mode);
    }

    [Fact]
    public void Options_put_local_branches_before_remote_ones_and_leave_out_the_current_branch()
    {
        GitBranch[] branches = [new("origin/x", "refs/remotes/origin/x", "1") { IsRemote = true }, new("main", "refs/heads/main", "2"), new("b", "refs/heads/b", "3")];

        var options = MergeViewModel.Options(branches, new GitRepositoryBranchStatus("main", null, 0, 0));

        Assert.Equal(["b", "origin/x"], options.Select(option => option.Name));
        Assert.Equal(["local branch", "remote branch"], options.Select(option => option.Detail));
    }

    [Fact]
    public async Task A_diverged_pull_offers_to_merge_the_upstream()
    {
        await OpenAsync(Behind(2, ahead: 1));
        var snapshot = _ui.H.Sessions.Current!;

        var action = _ui.Remote.DivergedAction(OperationOutcome.Rejected("Pull", "diverged", snapshot));

        Assert.NotNull(action);
        Assert.Equal("Merge origin/main…", action.Label);
        Assert.Equal(Upstream, action.Parameter);
        Assert.Null(_ui.Remote.DivergedAction(OperationOutcome.Succeeded("Pull", "ok", snapshot)));

        _ui.State.Show(OperationOutcome.Rejected("Pull", "diverged", snapshot), action);
        Assert.True(_ui.Overlay.Toast!.HasAction);
        Assert.Null(_ui.Overlay.Toast.Lifetime);
        _ui.Overlay.RunToastActionCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: MergeForm { Selected: not null } });

        Assert.Null(_ui.Overlay.Toast);
        Assert.Equal("origin/main", ((MergeForm)_ui.Overlay.Dialog!.Body!).Selected!.Name);
    }

    [Fact]
    public async Task Conflicts_select_the_first_conflicted_file_in_changes()
    {
        await OpenAsync();
        var conflicted = Harness.Status(Harness.File("a.txt", GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true)) with { InProgressOperation = GitOperationKind.Merge };
        _ui.H.Merge.Merged = _ => _ui.H.Git.Statuses[Harness.RepoA] = conflicted;
        _ui.H.Merge.Result = new MergeResult(MergeOutcome.Conflicted, ["a.txt"]);
        _ui.Workspace.ShowHistoryCommand.Execute(null);
        var (dialog, _) = await AskAsync(Feature);

        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Changes.SelectedWorking?.Path == "a.txt");

        Assert.True(_ui.Workspace.IsChanges);
        Assert.True(_ui.State.IsWarning);
    }
}
