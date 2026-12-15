using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>"Your changes are in the way" before a blocked switch, and Settings → General → Stash and re-apply without asking.</summary>
public sealed class SwitchStashTests
{
    private readonly Ui _ui = new();

    private static GitBranch Branch(string name, bool current = false, bool remote = false) =>
        new(name, (remote ? "refs/remotes/" : "refs/heads/") + name, "1234567890abcdef") { IsRemote = remote, IsCurrent = current, Remote = remote ? "origin" : null };

    private async Task OpenAsync(params GitFileStatus[] files)
    {
        _ui.H.Git.Branches.AddRange([Branch("main", current: true), Branch("topic"), Branch("origin/feature", remote: true)]);
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status(files));
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => _ui.Branches.Local.Count > 0);
    }

    private Task SwitchAsync() => _ui.BranchActions.SwitchCommand.ExecuteAsync(_ui.Branches.Local.Single(r => r.Name == "topic"));

    private async Task<DialogViewModel> DialogAsync()
    {
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: SwitchBlockersBody });
        return _ui.Overlay.Dialog!;
    }

    private static void Choose(DialogViewModel dialog, string result) => dialog.Buttons.Single(b => b.Result == result).Command.Execute(null);

    [Fact]
    public async Task A_switch_nothing_blocks_shows_no_dialog_and_stashes_nothing()
    {
        await OpenAsync(Harness.Modified("a.txt"));

        await SwitchAsync();

        Assert.Null(_ui.Overlay.Dialog);
        Assert.Empty(_ui.H.Stash.PushCalls);
        Assert.Equal("Switched to topic · your 1 change came with you", _ui.State.Message);
    }

    [Fact]
    public async Task A_blocked_switch_asks_and_re_applying_stashes_switches_and_pops()
    {
        await OpenAsync(Harness.Modified("a.txt"), Harness.Modified("b.txt"));
        _ui.H.Git.Differing["refs/heads/topic"] = ["b.txt"];

        var running = SwitchAsync();
        var dialog = await DialogAsync();

        Assert.Equal("Your changes are in the way", dialog.Title);
        Assert.Equal("1 of your changed files is also different on topic, so Git won't switch over them.", dialog.Subtitle);
        Assert.Equal(["b.txt"], ((SwitchBlockersBody)dialog.Body!).Paths);
        Assert.Equal(["Cancel", "Stash and switch", "Stash, switch and re-apply"], dialog.Buttons.Select(b => b.Label));
        Assert.True(dialog.Buttons[2].IsPrimary);
        Choose(dialog, SwitchStashViewModel.ReapplyResult);
        await running;

        Assert.Equal(["topic"], _ui.H.Git.SwitchCalls);
        Assert.Equal([true], _ui.H.Stash.ReapplyCalls);
        Assert.Equal("Switched to topic · your changes were stashed and re-applied", _ui.State.Message);
        Assert.False(_ui.Branches.IsOpen);
    }

    [Fact]
    public async Task Stash_and_switch_keeps_the_stash()
    {
        await OpenAsync(Harness.Modified("a.txt"));
        _ui.H.Git.Differing["refs/heads/topic"] = ["a.txt"];

        var running = SwitchAsync();
        Choose(await DialogAsync(), SwitchStashViewModel.KeepResult);
        await running;

        Assert.Empty(_ui.H.Stash.ReapplyCalls);
        Assert.Single(_ui.H.Stash.Stashes);
    }

    [Fact]
    public async Task Cancel_changes_nothing()
    {
        await OpenAsync(Harness.Modified("a.txt"));
        _ui.H.Git.Differing["refs/heads/topic"] = ["a.txt"];

        var running = SwitchAsync();
        Choose(await DialogAsync(), "cancel");
        await running;

        Assert.Empty(_ui.H.Stash.PushCalls);
        Assert.Empty(_ui.H.Git.SwitchCalls);
        Assert.True(_ui.Branches.IsOpen);
    }

    [Fact]
    public async Task Without_asking_the_dialog_is_skipped_and_the_changes_are_re_applied()
    {
        await OpenAsync(Harness.Modified("a.txt"));
        _ui.H.Git.Differing["refs/heads/topic"] = ["a.txt"];
        _ui.SwitchStash.Apply(true, true);

        await SwitchAsync();

        Assert.Null(_ui.Overlay.Dialog);
        Assert.Equal([true], _ui.H.Stash.ReapplyCalls);
        Assert.Empty(_ui.H.Git.SavedStates);
    }

    [Fact]
    public async Task Toggling_the_setting_saves_it()
    {
        await _ui.SwitchStash.ToggleCommand.ExecuteAsync(null);

        Assert.True(_ui.SwitchStash.WithoutAsking);
        Assert.True(Assert.Single(_ui.H.Git.SavedStates).Settings!.StashBlockedSwitch);
    }

    [Fact]
    public async Task Checking_out_a_remote_branch_asks_too()
    {
        await OpenAsync(Harness.Modified("a.txt"));
        _ui.H.Git.Differing["refs/remotes/origin/feature"] = ["a.txt"];
        var target = RemoteCheckoutTarget.For(Branch("origin/feature", remote: true), _ui.H.Git.Branches);

        var running = _ui.BranchActions.CheckOutRemoteCommand.ExecuteAsync(target);
        var dialog = await DialogAsync();
        Assert.Contains("also different on feature", dialog.Subtitle);
        Choose(dialog, SwitchStashViewModel.ReapplyResult);
        await running;

        Assert.Equal([("feature", "origin/feature")], _ui.H.Git.CheckOutRemoteCalls);
        Assert.Equal([true], _ui.H.Stash.ReapplyCalls);
    }

    [Fact]
    public void The_dialog_lists_eight_files_then_how_many_more()
    {
        var blockers = Enumerable.Range(1, 11).Select(i => Harness.Modified($"f{i}.txt")).ToArray();

        var body = new SwitchBlockersBody(blockers, hasUntracked: false, includeUntracked: true);

        Assert.Equal(8, body.Paths.Count);
        Assert.Equal("and 3 more", body.More);
    }

    [Fact]
    public void The_shell_hands_the_same_choice_to_create_at_and_tag_check_out()
    {
        Assert.Same(_ui.SwitchStash, _ui.BranchCreateAt.SwitchStash);
        Assert.Same(_ui.SwitchStash, _ui.SidebarLists.Tags.CheckOut.SwitchStash);
    }

    [Fact]
    public async Task Checking_out_a_tag_detached_asks_when_changes_are_in_the_way()
    {
        _ui.H.Tags.Tags.Add(new GitTag("v1.0", "1111111111aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", true, null));
        await OpenAsync(Harness.Modified("a.txt"));
        _ui.H.Git.Differing["refs/tags/v1.0"] = ["a.txt"];
        var tags = _ui.SidebarLists.Tags;
        await Ui.UntilAsync(() => tags.Count == 1);

        tags.CheckOut.CheckOutCommand.Execute(tags.Rows[0]);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog?.Title == "Check out v1.0");
        Choose(_ui.Overlay.Dialog!, TagCheckOutViewModel.DetachedResult);
        Choose(await DialogAsync(), SwitchStashViewModel.ReapplyResult);
        await Ui.UntilAsync(() => _ui.H.Tags.CheckedOut.Count == 1);
        await Ui.UntilAsync(() => _ui.State.Message?.Contains("HEAD is detached", StringComparison.Ordinal) == true);

        Assert.Equal("Checked out v1.0 · your changes were stashed and re-applied. HEAD is detached: commits made now belong to no branch until you create one.", _ui.State.Message);
        Assert.Equal([true], _ui.H.Stash.ReapplyCalls);
    }

    [Fact]
    public async Task Creating_a_branch_at_a_commit_and_switching_asks_when_changes_are_in_the_way()
    {
        const string Id = "91ac4d2700000000000000000000000000000000";
        await OpenAsync(Harness.Modified("a.txt"));
        _ui.H.Git.Differing[Id] = ["a.txt"];

        _ui.BranchCreateAt.ShowCommand.Execute(new GitCommitSummary(Id, "Older", string.Empty, DateTimeOffset.Now, []));
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: BranchCreateAtForm });
        var form = (BranchCreateAtForm)_ui.Overlay.Dialog!.Body!;
        form.Name = "spike";
        form.SwitchToIt = true;
        Choose(_ui.Overlay.Dialog!, DialogViewModel.Confirmed);
        var dialog = await DialogAsync();
        Assert.Contains("also different on spike", dialog.Subtitle);
        Choose(dialog, SwitchStashViewModel.KeepResult);
        await Ui.UntilAsync(() => _ui.H.Git.CreateAtCalls.Count == 1);
        await Ui.UntilAsync(() => _ui.State.Message?.StartsWith("Created spike", StringComparison.Ordinal) == true);

        Assert.Equal("Created spike at 91ac4d27 and switched to it · your changes are in the stash list (GitGui: automatic stash on switch to spike)", _ui.State.Message);
    }

    [Fact]
    public async Task Creating_a_branch_without_switching_never_asks()
    {
        const string Id = "91ac4d2700000000000000000000000000000000";
        await OpenAsync(Harness.Modified("a.txt"));
        _ui.H.Git.Differing[Id] = ["a.txt"];

        _ui.BranchCreateAt.ShowCommand.Execute(new GitCommitSummary(Id, "Older", string.Empty, DateTimeOffset.Now, []));
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is { Body: BranchCreateAtForm });
        var form = (BranchCreateAtForm)_ui.Overlay.Dialog!.Body!;
        form.Name = "spike";
        form.SwitchToIt = false;
        Choose(_ui.Overlay.Dialog!, DialogViewModel.Confirmed);
        await Ui.UntilAsync(() => _ui.H.Git.CreateAtCalls.Count == 1);

        Assert.Empty(_ui.H.Git.DifferingCalls);
        Assert.Empty(_ui.H.Stash.PushCalls);
    }

    private static GitFileStatus Untracked(string path) => Harness.File(path, GitFileState.Untracked, GitFileState.Untracked);

    [Fact]
    public async Task Unticking_include_untracked_stashes_without_them_and_is_remembered()
    {
        await OpenAsync(Harness.Modified("a.txt"), Untracked("notes.txt"));
        _ui.H.Git.Differing["refs/heads/topic"] = ["a.txt"];

        var running = SwitchAsync();
        var dialog = await DialogAsync();
        var body = (SwitchBlockersBody)dialog.Body!;
        Assert.True(body.HasUntracked);
        Assert.True(body.CanChooseUntracked);
        Assert.True(body.IncludeUntracked);
        Assert.StartsWith("git stash push -u ", dialog.Command);
        body.IncludeUntracked = false;
        Assert.StartsWith("git stash push  ", dialog.Command);
        Choose(dialog, SwitchStashViewModel.ReapplyResult);
        await running;

        Assert.Equal([("GitGui: automatic stash on switch to topic", false)], _ui.H.Stash.PushCalls);
        Assert.False(_ui.SwitchStash.IncludeUntracked);
        Assert.False(_ui.H.Git.SavedStates[^1].Settings!.StashUntrackedOnSwitch);
    }

    [Fact]
    public async Task An_untracked_file_in_the_way_is_always_stashed()
    {
        await OpenAsync(Harness.Modified("a.txt"), Untracked("new.txt"));
        _ui.H.Git.Differing["refs/heads/topic"] = ["new.txt"];
        _ui.SwitchStash.Apply(false, false);

        var running = SwitchAsync();
        var dialog = await DialogAsync();
        var body = (SwitchBlockersBody)dialog.Body!;
        Assert.True(body.UntrackedBlocks);
        Assert.False(body.CanChooseUntracked);
        Assert.True(body.IncludeUntracked);
        Choose(dialog, SwitchStashViewModel.ReapplyResult);
        await running;

        Assert.Equal([("GitGui: automatic stash on switch to topic", true)], _ui.H.Stash.PushCalls);
        Assert.False(_ui.SwitchStash.IncludeUntracked); // a forced tick is not remembered
    }

    [Fact]
    public async Task Without_untracked_files_the_tick_box_is_hidden()
    {
        await OpenAsync(Harness.Modified("a.txt"));
        _ui.H.Git.Differing["refs/heads/topic"] = ["a.txt"];

        var running = SwitchAsync();
        var dialog = await DialogAsync();
        Assert.False(((SwitchBlockersBody)dialog.Body!).HasUntracked);
        Choose(dialog, "cancel");
        await running;
    }

    [Fact]
    public async Task Without_asking_the_untracked_setting_decides()
    {
        await OpenAsync(Harness.Modified("a.txt"), Untracked("notes.txt"));
        _ui.H.Git.Differing["refs/heads/topic"] = ["a.txt"];
        _ui.SwitchStash.Apply(true, false);

        await SwitchAsync();

        Assert.Equal([("GitGui: automatic stash on switch to topic", false)], _ui.H.Stash.PushCalls);
    }

    [Fact]
    public async Task The_untracked_setting_toggles_and_saves()
    {
        await _ui.SwitchStash.ToggleUntrackedCommand.ExecuteAsync(null);

        Assert.False(_ui.SwitchStash.IncludeUntracked);
        Assert.False(Assert.Single(_ui.H.Git.SavedStates).Settings!.StashUntrackedOnSwitch);
    }
}
