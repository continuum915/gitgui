using GitGui.App.ViewModels;
using GitGui.Application.Operations;
using GitGui.Application.Rebase;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The rebase workflow and dialog, the pushed-commits warning, result toasts and the diverged-pull action.</summary>
public sealed class RebaseDialogTests
{
    private const string Feature = "refs/heads/feature";
    private const string Upstream = "refs/remotes/origin/main";
    private readonly Ui _ui = new();

    private RebaseViewModel Rebase => _ui.Rebase;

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

    // Starts the rebase; it waits on the dialog, so it is not awaited here.
    private async Task<(DialogViewModel Dialog, RebaseForm Form)> AskAsync(string? onto = null)
    {
        var previous = _ui.Overlay.Dialog;
        _ = Rebase.ShowCommand.ExecuteAsync(onto);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: RebaseForm { IsLoading: false } } shown && !ReferenceEquals(shown, previous));
        var dialog = _ui.Overlay.Dialog!;
        return (dialog, (RebaseForm)dialog.Body!);
    }

    private static void Choose(DialogViewModel dialog, string result) =>
        dialog.Buttons.Single(button => button.Result == result).Command.Execute(null);

    private static GitRepositoryStatus Behind(int behind, int ahead = 0) =>
        Harness.Status() with { Branch = new GitRepositoryBranchStatus("main", "origin/main", ahead, behind) };

    [Fact]
    public async Task The_button_says_why_it_is_unavailable()
    {
        Assert.Equal("Open a repository first", Rebase.Hint);

        await OpenAsync(Harness.Status() with { InProgressOperation = GitOperationKind.CherryPick });

        await Ui.UntilAsync(() => Rebase.Hint?.Contains("A cherry-pick is in progress", StringComparison.Ordinal) == true);
        Assert.False(Rebase.ShowCommand.CanExecute(null));
        Assert.Equal(Rebase.Hint, Rebase.Tooltip);
    }

    [Fact]
    public async Task The_upstream_is_preselected_when_behind_and_the_command_is_explicit()
    {
        await OpenAsync(Behind(3));

        var (dialog, form) = await AskAsync();

        Assert.Equal("Rebase main onto origin/main", dialog.Title);
        Assert.Equal("Replays 2 commits onto origin/main", form.PreviewLine);
        Assert.Equal(["commit 1", "commit 2"], form.Commits.Select(row => row.Subject));
        Assert.Equal("git rebase --merge --no-rebase-merges --no-update-refs --no-autosquash --no-autostash origin/main", dialog.Command);
        Assert.Equal(DialogTone.Info, dialog.Tone);
        Assert.True(form.CanSubmit);
    }

    [Fact]
    public async Task Without_being_behind_nothing_is_preselected()
    {
        await OpenAsync();

        var (dialog, form) = await AskAsync();

        Assert.Null(form.Selected);
        Assert.Equal("Rebase main", dialog.Title);
        Assert.False(form.CanSubmit);
    }

    [Fact]
    public async Task Up_to_date_disables_rebase_and_a_dirty_tree_offers_autostash()
    {
        await OpenAsync(Harness.Status(Harness.Modified("a.txt")));
        _ui.H.Rebase.Previews[Feature] = FakeRebase.Make(Feature, RebasePreviewKind.UpToDate);

        var (dialog, form) = await AskAsync(Feature);

        Assert.Equal("Already up to date: main contains feature.", form.PreviewLine);
        Assert.False(form.CanSubmit);
        Assert.True(form.ShowsAutostash);
        Assert.Contains("--autostash feature", dialog.Command, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Conflicts_dropped_flattened_and_pushed_commits_are_shown_and_warn()
    {
        await OpenAsync();
        var preview = FakeRebase.Make(Feature, RebasePreviewKind.Conflicts, 60) with
        {
            Dropped = 1,
            Flattened = 2,
            Upstream = "origin/main",
            Pushed = 3
        };
        _ui.H.Rebase.Previews[Feature] = preview with { StopsAt = new RebaseStop(2, preview.Commits[1], ["a.txt", "b.txt"]) };

        var (dialog, form) = await AskAsync(Feature);

        Assert.Equal(RebasePreviewText.CommitLimit, form.Commits.Count);
        Assert.Equal("and 10 more", form.MoreCommits);
        Assert.Equal(["1 commit is already in feature and will be dropped", "2 merge commits will be flattened"], form.Notes);
        Assert.StartsWith("Stops at commit 2 of 60 (commit 2) with conflicts in 2 files.", form.ConflictLine, StringComparison.Ordinal);
        Assert.Equal(["a.txt", "b.txt"], form.ConflictPaths);
        Assert.StartsWith("3 of these commits are already on origin/main. After rebasing you will need to force push", form.PushedWarning, StringComparison.Ordinal);
        Assert.Equal(DialogTone.Warning, dialog.Tone);
        Assert.True(form.CanSubmit); // warn, don't restrict
    }

    [Fact]
    public async Task A_moved_branch_since_the_preview_changes_nothing()
    {
        await OpenAsync();
        var (dialog, _) = await AskAsync(Feature);
        _ui.H.Rebase.Now = new RebaseCommits("head", "moved");

        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is not null);

        Assert.Empty(_ui.H.Rebase.RebaseCalls);
        Assert.Contains("moved since the rebase was previewed", _ui.Overlay.Toast!.Message, StringComparison.Ordinal);
        Assert.True(_ui.Overlay.Toast.IsWarning);
    }

    [Fact]
    public async Task A_replay_that_rewrote_pushed_commits_offers_force_push()
    {
        await OpenAsync(Behind(0, ahead: 0));
        _ui.H.Rebase.Result = new RebaseResult(RebaseOutcome.Replayed, 2, 2, []) { RewroteUpstreamCommits = true };
        var (dialog, _) = await AskAsync(Feature);

        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is not null);

        Assert.Equal(new RebaseRequest(Feature, false), Assert.Single(_ui.H.Rebase.RebaseCalls));
        Assert.Equal("Rebased main onto feature · 2 commits replayed", _ui.Overlay.Toast!.Message);
        Assert.Equal("Force push…", _ui.Overlay.Toast.Action?.Label);
    }

    [Fact]
    public async Task A_fast_forward_says_so_without_force_push()
    {
        await OpenAsync();
        _ui.H.Rebase.Previews[Feature] = FakeRebase.Make(Feature, RebasePreviewKind.FastForward, 4);
        _ui.H.Rebase.Result = new RebaseResult(RebaseOutcome.FastForwarded, 0, 0, []);
        var (dialog, form) = await AskAsync(Feature);
        Assert.Equal("Fast-forward · 4 commits", form.PreviewLine);

        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Overlay.Toast is not null);

        Assert.Equal("Fast-forwarded main to feature · 4 commits", _ui.Overlay.Toast!.Message);
        Assert.Null(_ui.Overlay.Toast.Action);
    }

    [Fact]
    public async Task A_rebase_that_stops_warns_and_selects_the_first_conflict()
    {
        await OpenAsync();
        var conflicted = Harness.Status(Harness.File("a.txt", GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true)) with { InProgressOperation = GitOperationKind.Rebase };
        _ui.H.Rebase.Rebased = _ => _ui.H.Git.Statuses[Harness.RepoA] = conflicted;
        _ui.H.Rebase.Result = new RebaseResult(RebaseOutcome.Stopped, 2, 3, ["a.txt"]);
        var (dialog, _) = await AskAsync(Feature);

        Choose(dialog, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.Changes.SelectedWorking?.Path == "a.txt");

        Assert.Equal("Rebase stopped at commit 2 of 3 · 1 file has conflicts", _ui.Overlay.Toast!.Message);
        Assert.True(_ui.Overlay.Toast.IsWarning);
    }

    [Fact]
    public async Task A_diverged_pull_offers_merge_and_rebase_onto_the_upstream()
    {
        await OpenAsync(Behind(2, ahead: 1));
        var snapshot = _ui.H.Sessions.Current!;
        var refused = OperationOutcome.Rejected("Pull", "diverged", snapshot);

        var rebase = _ui.Remote.DivergedRebaseAction(refused);

        Assert.Equal(("Rebase onto origin/main…", (object?)Upstream), (rebase?.Label, rebase?.Parameter));
        Assert.Null(_ui.Remote.DivergedRebaseAction(OperationOutcome.Succeeded("Pull", "ok", snapshot)));

        _ui.State.Show(refused, _ui.Remote.DivergedAction(refused), rebase);
        Assert.Equal("Merge origin/main…", _ui.Overlay.Toast!.Action?.Label);
        Assert.True(_ui.Overlay.Toast.HasSecondAction);
        _ui.Overlay.RunToastActionCommand.Execute(_ui.Overlay.Toast.SecondAction);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: RebaseForm { Selected: not null } });

        Assert.Null(_ui.Overlay.Toast);
        Assert.Equal("origin/main", ((RebaseForm)_ui.Overlay.Dialog!.Body!).Selected!.Name);
    }

    [Fact]
    public void A_detached_head_is_named_with_its_short_id() =>
        Assert.Equal("detached HEAD (a1b2c3d)", RebaseWorkflow.Current(new GitRepositoryBranchStatus("(detached)", null, 0, 0) { HeadId = "a1b2c3d4e5" }));
}
