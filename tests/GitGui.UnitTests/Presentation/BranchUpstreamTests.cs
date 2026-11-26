using GitGui.App.ViewModels;
using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The upstream workflow's prechecks and plan, the dialog's list and buttons, the row menu and the palette row.</summary>
public sealed class BranchUpstreamTests
{
    private readonly Ui _ui = new();

    private static GitBranch Local(string name, string? upstream = null, bool gone = false, int ahead = 0, int behind = 0, bool current = false, string? worktree = null) =>
        new(name, "refs/heads/" + name, "abcdef0123456789abcdef0123456789abcdef01")
        {
            Upstream = upstream, UpstreamGone = gone, Ahead = ahead, Behind = behind, IsCurrent = current, WorktreePath = worktree, TipSubject = $"Tip of {name}"
        };

    private static GitBranch Remote(string name, string remote = "origin") =>
        new(name, "refs/remotes/" + name, "1234567890abcdef1234567890abcdef12345678") { IsRemote = true, Remote = remote, TipSubject = $"Remote tip of {name}" };

    private static GitBranch[] Remotes() =>
        [Remote("origin/main"), Remote("origin/feature/x"), Remote("origin/zeta"), Remote("upstream/feature/x", "upstream"), Remote("upstream/alpha", "upstream")];

    private async Task OpenAsync(GitRepositoryStatus? status = null, params GitBranch[] branches)
    {
        _ui.H.Git.Branches.AddRange(branches.Length == 0
            ? [Local("main", "origin/main", current: true), Local("feature/x"), Local("tracked", "origin/zeta"), .. Remotes()]
            : branches);
        _ui.H.Git.AddRepository(Harness.RepoA, status ?? Harness.Status());
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
    }

    private Task<OperationOutcome> SetAsync(string name, string? remoteBranch)
    {
        var snapshot = _ui.H.Sessions.Current!;
        return _ui.H.BranchEdits.SetUpstreamAsync(new SetUpstreamRequest(snapshot.Session.Id, snapshot.Revision, name, remoteBranch));
    }

    private static DialogButton? Button(DialogViewModel dialog, string result) => dialog.Buttons.SingleOrDefault(button => button.Result == result);

    private static IEnumerable<string> Names(BranchUpstreamForm form) => form.Groups.SelectMany(group => group.Options).Select(option => option.Name);

    private IEnumerable<PaletteItem> Palette() => PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace);

    [Fact]
    public async Task Setting_changing_and_stopping_toast_and_call_Git()
    {
        await OpenAsync();

        var set = await SetAsync("feature/x", "origin/feature/x");
        var changed = await SetAsync("feature/x", "upstream/feature/x");
        var stopped = await SetAsync("feature/x", null);

        Assert.Equal("feature/x now tracks origin/feature/x", set.Message);
        Assert.Equal("feature/x now tracks upstream/feature/x", changed.Message);
        Assert.Equal("feature/x no longer tracks an upstream", stopped.Message);
        Assert.Equal([("feature/x", "origin/feature/x"), ("feature/x", "upstream/feature/x"), ("feature/x", (string?)null)], _ui.H.Git.SetUpstreamCalls);
    }

    [Fact]
    public async Task Gone_branches_untracked_stops_and_unchanged_choices_are_refused_up_front()
    {
        await OpenAsync();

        Assert.Equal("Branch 'nope' no longer exists. Reopen the branch list.", (await SetAsync("nope", "origin/main")).Message);
        Assert.Equal("origin/pruned no longer exists. Fetch to update the remote branches.", (await SetAsync("feature/x", "origin/pruned")).Message);
        Assert.Equal("'feature/x' does not track an upstream; nothing was changed.", (await SetAsync("feature/x", null)).Message);
        Assert.Equal("'tracked' already tracks origin/zeta; nothing was changed.", (await SetAsync("tracked", "origin/zeta")).Message);
        Assert.Empty(_ui.H.Git.SetUpstreamCalls);
    }

    [Fact]
    public async Task A_local_branch_with_the_remote_branchs_name_is_not_a_remote_branch()
    {
        await OpenAsync(null, Local("main", current: true), Local("origin/x"));

        var outcome = await SetAsync("main", "origin/x");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("origin/x no longer exists", outcome.Message);
    }

    [Fact]
    public async Task A_branch_checked_out_in_another_worktree_can_change_its_upstream()
    {
        await OpenAsync(null, Local("main", current: true), Local("held", worktree: @"C:\src\held"), Remote("origin/held"));

        var outcome = await SetAsync("held", "origin/held");

        Assert.True(outcome.IsSuccess, outcome.Message);
    }

    [Fact]
    public async Task Git_refusing_is_a_warning_with_its_details()
    {
        await OpenAsync();
        _ui.H.Git.SetUpstreamFailure = new GitCommandException("Git did not make 'feature/x' track 'origin/main'.", new GitCommandResult(128, string.Empty, "fatal: the requested upstream branch 'origin/main' does not exist"), isRefusal: true);

        var outcome = await SetAsync("feature/x", "origin/main");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("does not exist", outcome.Details);
    }

    [Fact]
    public void Tracking_nothing_groups_by_remote_puts_the_same_short_name_first_and_preselects_it()
    {
        var (dialog, form) = BranchUpstreamViewModel.Dialog(Local("feature/x"), [Local("main"), .. Remotes()]);

        Assert.Equal("Upstream of feature/x", dialog.Title);
        Assert.Equal("Tip abcdef01 · Tip of feature/x", dialog.Subtitle);
        Assert.Equal("Tracks nothing", form.CurrentLine);
        Assert.Equal(["origin", "upstream"], form.Groups.Select(group => group.Remote));
        Assert.Equal(["origin/feature/x", "origin/main", "origin/zeta", "upstream/feature/x", "upstream/alpha"], Names(form));
        Assert.Equal("origin/feature/x", form.Selected?.Name);
        Assert.Equal("git branch --set-upstream-to=origin/feature/x -- feature/x", dialog.Command);
        Assert.Equal(["Cancel", "Set upstream"], dialog.Buttons.Select(button => button.Label)); // nothing to stop
        Assert.True(Button(dialog, DialogViewModel.Confirmed)!.Command.CanExecute(null));
        Assert.Empty(dialog.Callouts);
    }

    [Fact]
    public void Tracking_something_shows_the_distance_and_enables_Set_only_for_another_choice()
    {
        var (dialog, form) = BranchUpstreamViewModel.Dialog(Local("main", "origin/main", ahead: 2, behind: 1), Remotes());
        var set = Button(dialog, DialogViewModel.Confirmed)!;

        Assert.Equal("Tracks origin/main · 2 ahead, 1 behind", form.CurrentLine);
        Assert.Equal("origin/main", form.Selected?.Name);
        Assert.Equal("tracked now", form.Selected!.Detail);
        Assert.False(set.Command.CanExecute(null));
        Assert.Equal(["Cancel", "Stop tracking", "Set upstream"], dialog.Buttons.Select(button => button.Label));

        form.ChooseCommand.Execute(form.Groups[1].Options[0]);

        Assert.Equal("upstream/alpha", form.Selected?.Name);
        Assert.True(set.Command.CanExecute(null));
        Assert.Equal("git branch --set-upstream-to=upstream/alpha -- main", dialog.Command);
    }

    [Theory]
    [InlineData(0, 0, "Tracks origin/main · up to date")]
    [InlineData(3, 0, "Tracks origin/main · 3 ahead")]
    [InlineData(0, 4, "Tracks origin/main · 4 behind")]
    public void The_current_line_reads_the_distance(int ahead, int behind, string expected) =>
        Assert.Equal(expected, BranchUpstreamViewModel.Dialog(Local("main", "origin/main", ahead: ahead, behind: behind), Remotes()).Form.CurrentLine);

    [Fact]
    public void A_gone_upstream_is_named_and_nothing_is_preselected()
    {
        var (dialog, form) = BranchUpstreamViewModel.Dialog(Local("feature/x", "origin/feature/x", gone: true), [Remote("origin/main"), Remote("origin/feature/x-2")]);

        Assert.Equal("Tracks origin/feature/x, which no longer exists", form.CurrentLine);
        Assert.Null(form.Selected);
        Assert.False(Button(dialog, DialogViewModel.Confirmed)!.Command.CanExecute(null));
        Assert.NotNull(Button(dialog, BranchUpstreamViewModel.Stop));
        Assert.Equal("git branch --unset-upstream -- feature/x", dialog.Command);
    }

    [Fact]
    public void A_local_upstream_shows_read_only_and_can_only_be_stopped()
    {
        var (dialog, form) = BranchUpstreamViewModel.Dialog(Local("topic", "main"), [Local("main"), .. Remotes()]);

        Assert.True(form.IsLocalUpstream);
        Assert.StartsWith("Tracks the local branch main.", form.CurrentLine);
        Assert.DoesNotContain("main", Names(form));
        Assert.Null(form.Selected);
        Assert.NotNull(Button(dialog, BranchUpstreamViewModel.Stop));
    }

    [Fact]
    public void No_remote_branches_says_Push_publishes_it()
    {
        var (dialog, form) = BranchUpstreamViewModel.Dialog(Local("feature/x"), [Local("main")]);

        Assert.False(form.HasRemoteBranches);
        Assert.False(form.HasNoMatch);
        Assert.Equal(["No remote branches yet. Push the branch to publish it."], dialog.Callouts.Select(callout => callout.Text));
        Assert.Null(dialog.Command);
        Assert.False(Button(dialog, DialogViewModel.Confirmed)!.Command.CanExecute(null));
    }

    [Fact]
    public async Task The_filter_narrows_the_groups_chooses_a_match_and_Enter_sets_it()
    {
        var (dialog, form) = BranchUpstreamViewModel.Dialog(Local("feature/x"), Remotes());

        form.Filter = "alpha";
        Assert.Equal(["upstream/alpha"], Names(form));
        Assert.Equal("upstream/alpha", form.Selected?.Name);

        form.Filter = "nothing-like-this";
        Assert.True(form.HasNoMatch);
        Assert.Null(form.Selected);
        form.SubmitCommand.Execute(null);
        Assert.False(dialog.IsClosed);

        form.Filter = "zeta";
        form.SubmitCommand.Execute(null);
        Assert.Equal(DialogViewModel.Confirmed, await dialog.Result);
    }

    [Fact]
    public async Task Confirming_from_a_row_sets_the_upstream_toasts_and_reloads_the_lists()
    {
        await OpenAsync();
        await Ui.UntilAsync(() => _ui.SidebarLists.Branches.Count == 3);
        var row = _ui.SidebarLists.Branches.Single(row => row.Name == "feature/x");

        _ = _ui.BranchUpstream.ShowCommand.ExecuteAsync(row.Row);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: BranchUpstreamForm });
        Button(_ui.Overlay.Dialog!, DialogViewModel.Confirmed)!.Command.Execute(null);
        await Ui.UntilAsync(() => _ui.State.Message?.Contains("now tracks", StringComparison.Ordinal) == true);

        Assert.Equal("feature/x now tracks origin/feature/x", _ui.State.Message);
        await Ui.UntilAsync(() => _ui.SidebarLists.Branches.Single(row => row.Name == "feature/x").Row.Branch.Upstream == "origin/feature/x");
    }

    [Fact]
    public async Task Stop_tracking_from_the_palette_unsets_the_current_branch()
    {
        await OpenAsync();

        var item = Palette().Single(item => item.RecentKey == "Set upstream of the current branch…");
        Assert.Equal("Set upstream of main…", item.Label);
        Assert.Null(item.Reason!());
        item.Command.Execute(item.Parameter);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: BranchUpstreamForm });
        Assert.Equal("Upstream of main", _ui.Overlay.Dialog!.Title);
        Button(_ui.Overlay.Dialog, BranchUpstreamViewModel.Stop)!.Command.Execute(null);
        await Ui.UntilAsync(() => _ui.H.Git.SetUpstreamCalls.Count == 1);

        Assert.Equal(("main", (string?)null), _ui.H.Git.SetUpstreamCalls[0]);
    }

    [Fact]
    public async Task The_palette_row_is_dimmed_with_its_reason()
    {
        Assert.Equal("Open a repository first.", Palette().Single(item => item.RecentKey == "Set upstream of the current branch…").Reason!());

        var detached = Harness.Status() with { Branch = new GitRepositoryBranchStatus("(detached)", null, 0, 0) };
        await OpenAsync(detached);
        var item = Palette().Single(item => item.RecentKey == "Set upstream of the current branch…");

        Assert.Equal("Set upstream of the current branch…", item.Label);
        Assert.Equal("HEAD is detached: no branch is checked out to set an upstream for.", item.Reason!());
        Assert.False(item.Command.CanExecute(item.Parameter));
    }

    [Fact]
    public void Push_points_an_odd_upstream_to_the_dialog()
    {
        var (_, refusal) = PushTargets.Resolve(new GitRepositoryBranchStatus("main", "elsewhere/main", 1, 0), ["origin"]);

        Assert.Equal("The upstream 'elsewhere/main' is not a configured remote branch. Choose another with Set upstream… on the branch.", refusal);
    }
}
