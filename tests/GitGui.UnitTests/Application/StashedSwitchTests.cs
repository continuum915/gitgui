using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>Switching with local changes in the way: the blocking-change read, and stash → switch → re-apply.</summary>
public sealed class StashedSwitchTests
{
    private readonly Harness _h = new();

    private static GitBranch Branch(string name, bool current = false, bool remote = false, string? upstream = null) =>
        new(name, (remote ? "refs/remotes/" : "refs/heads/") + name, "1234567890abcdef") { IsRemote = remote, IsCurrent = current, Upstream = upstream };

    private async Task OpenAsync(params GitFileStatus[] files)
    {
        _h.Git.Branches.AddRange([Branch("main", current: true), Branch("topic")]);
        await _h.OpenAAsync(files);
    }

    private Task<OperationOutcome> SwitchAsync(SwitchStash stash, string name = "topic", bool includeUntracked = true)
    {
        var current = _h.Sessions.Current!;
        return _h.BranchChanges.SwitchAsync(new SwitchBranchRequest(current.Session.Id, current.Revision, name) { Stash = new SwitchStashChoice(stash, includeUntracked) });
    }

    [Fact]
    public void Blockers_are_the_changed_files_whose_path_differs_on_the_target_including_a_renames_old_path()
    {
        GitFileStatus[] files =
        [
            Harness.Modified("a.txt"),
            Harness.Modified("b.txt"),
            Harness.File("new.txt", GitFileState.Renamed, GitFileState.Unmodified, original: "old.txt"),
            Harness.File("u.txt", GitFileState.Untracked, GitFileState.Untracked)
        ];

        Assert.Equal(["b.txt", "new.txt", "u.txt"], SwitchBlockers.Find(files, ["b.txt", "old.txt", "u.txt", "other.txt"]).Select(file => file.Path));
        Assert.Empty(SwitchBlockers.Find(files, []));
    }

    [Fact]
    public async Task The_read_asks_git_for_the_paths_differing_from_the_local_branch()
    {
        await OpenAsync(Harness.Modified("a.txt"), Harness.Modified("b.txt"));
        _h.Git.Differing["refs/heads/topic"] = ["b.txt", "c.txt"];

        var blockers = await _h.BranchChanges.BlockersAsync(_h.Sessions.Current!, "topic");

        Assert.Equal(["b.txt"], blockers.Select(file => file.Path));
    }

    [Fact]
    public async Task A_clean_working_tree_has_no_blockers_and_git_is_not_asked()
    {
        await OpenAsync();

        Assert.Empty(await _h.BranchChanges.BlockersAsync(_h.Sessions.Current!, "topic"));
        Assert.Empty(_h.Git.DifferingCalls);
    }

    [Fact]
    public async Task A_remote_branch_already_tracked_locally_is_checked_against_that_local_branch()
    {
        _h.Git.Branches.AddRange([Branch("main", current: true), Branch("feature", upstream: "origin/feature"), Branch("origin/feature", remote: true), Branch("origin/other", remote: true)]);
        await _h.OpenAAsync(Harness.Modified("a.txt"));

        await _h.BranchChanges.RemoteBlockersAsync(_h.Sessions.Current!, "origin/feature");
        await _h.BranchChanges.RemoteBlockersAsync(_h.Sessions.Current!, "origin/other");

        Assert.Equal(["refs/heads/feature", "refs/remotes/origin/other"], _h.Git.DifferingCalls);
    }

    [Fact]
    public async Task Reapply_stashes_with_untracked_switches_and_pops_the_stash()
    {
        await OpenAsync(Harness.Modified("a.txt"));

        var outcome = await SwitchAsync(SwitchStash.Reapply);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal([("GitGui: automatic stash on switch to topic", true)], _h.Stash.PushCalls);
        Assert.Equal(["topic"], _h.Git.SwitchCalls);
        Assert.Equal([true], _h.Stash.ReapplyCalls);
        Assert.Empty(_h.Stash.Stashes);
        Assert.Equal("Switched to topic · your changes were stashed and re-applied", outcome.Message);
    }

    [Fact]
    public void The_stash_message_is_recognised_as_an_automatic_stash()
    {
        Assert.True(GitUncommittedConflict.LooksLikeAutostash(SwitchBlockers.StashMessage("topic")));
    }

    [Fact]
    public async Task A_conflicting_reapply_still_switches_and_keeps_the_stash()
    {
        await OpenAsync(Harness.Modified("a.txt"));
        _h.Stash.ApplyResult = GitStashApplyResult.Conflicts;

        var outcome = await SwitchAsync(SwitchStash.Reapply);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Single(_h.Stash.Stashes);
        Assert.Contains("re-applying your changes conflicted", outcome.Message);
    }

    [Fact]
    public async Task When_the_index_could_not_be_restored_the_toast_says_unstaged()
    {
        await OpenAsync(Harness.StagedModified("a.txt"));
        _h.Stash.IndexKept = false;

        var outcome = await SwitchAsync(SwitchStash.Reapply);

        Assert.Equal("Switched to topic · your changes were stashed and re-applied (unstaged)", outcome.Message);
    }

    [Fact]
    public async Task Keep_leaves_the_stash_in_the_list()
    {
        await OpenAsync(Harness.Modified("a.txt"));

        var outcome = await SwitchAsync(SwitchStash.Keep);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Empty(_h.Stash.ReapplyCalls);
        Assert.Single(_h.Stash.Stashes);
        Assert.Equal("Switched to topic · your changes are in the stash list (GitGui: automatic stash on switch to topic)", outcome.Message);
    }

    [Fact]
    public async Task A_refused_switch_puts_the_changes_back_and_says_so()
    {
        await OpenAsync(Harness.Modified("a.txt"));
        _h.Git.SwitchFailure = new GitCommandException("Git refused to switch to 'topic', so nothing was changed.", new GitCommandResult(1, "", "error: boom"), isRefusal: true);

        var outcome = await SwitchAsync(SwitchStash.Reapply);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal([true], _h.Stash.ReapplyCalls);
        Assert.Empty(_h.Stash.Stashes);
        Assert.EndsWith("Your changes were stashed and put back.", outcome.Message);
        Assert.Contains("boom", outcome.Details);
    }

    [Fact]
    public async Task A_refused_switch_whose_put_back_conflicts_points_at_the_stash()
    {
        await OpenAsync(Harness.Modified("a.txt"));
        _h.Git.SwitchFailure = new GitCommandException("Git refused.", new GitCommandResult(1, "", ""), isRefusal: true);
        _h.Stash.ApplyResult = GitStashApplyResult.Conflicts;

        var outcome = await SwitchAsync(SwitchStash.Reapply);

        Assert.EndsWith("Your changes are in the stash list as 'GitGui: automatic stash on switch to topic'.", outcome.Message);
    }

    [Fact]
    public async Task Conflicted_files_are_refused_before_anything_is_stashed()
    {
        await OpenAsync(Harness.File("a.txt", GitFileState.Modified, GitFileState.Modified, unmerged: true));

        var outcome = await SwitchAsync(SwitchStash.Reapply);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("Resolve the conflicted files first", outcome.Message);
        Assert.Empty(_h.Stash.PushCalls);
        Assert.Empty(_h.Git.SwitchCalls);
    }

    [Fact]
    public async Task Without_a_stash_choice_the_switch_is_as_before()
    {
        await OpenAsync(Harness.Modified("a.txt"));

        var outcome = await SwitchAsync(SwitchStash.None);

        Assert.Empty(_h.Stash.PushCalls);
        Assert.Equal("Switched to topic · your 1 change came with you", outcome.Message);
    }

    [Fact]
    public async Task Checking_out_a_remote_branch_can_stash_and_reapply_too()
    {
        _h.Git.Branches.AddRange([Branch("main", current: true), Branch("origin/feature", remote: true)]);
        await _h.OpenAAsync(Harness.Modified("a.txt"));
        var current = _h.Sessions.Current!;

        var outcome = await _h.BranchChanges.CheckOutRemoteAsync(new CheckOutRemoteRequest(current.Session.Id, current.Revision, "origin/feature", "feature") { Stash = SwitchStashChoice.Reapply });

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal([("GitGui: automatic stash on switch to feature", true)], _h.Stash.PushCalls);
        Assert.Equal("Created feature from origin/feature and switched to it · your changes were stashed and re-applied", outcome.Message);
    }

    [Fact]
    public async Task Leaving_untracked_files_out_stashes_without_u()
    {
        await OpenAsync(Harness.Modified("a.txt"), Harness.File("u.txt", GitFileState.Untracked, GitFileState.Untracked));

        var outcome = await SwitchAsync(SwitchStash.Reapply, includeUntracked: false);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal([("GitGui: automatic stash on switch to topic", false)], _h.Stash.PushCalls);
    }

    [Fact]
    public async Task With_only_untracked_changes_left_out_nothing_is_stashed()
    {
        await OpenAsync(Harness.File("u.txt", GitFileState.Untracked, GitFileState.Untracked));

        var outcome = await SwitchAsync(SwitchStash.Reapply, includeUntracked: false);

        Assert.Empty(_h.Stash.PushCalls);
        Assert.Equal("Switched to topic · your 1 change came with you", outcome.Message);
    }
}
