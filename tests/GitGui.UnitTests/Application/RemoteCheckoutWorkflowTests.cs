using GitGui.Application.Branches;
using GitGui.Application.Operations;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>What the workflow decides before Git runs.</summary>
public sealed class RemoteCheckoutWorkflowTests
{
    private const string RemoteBranch = "origin/feature/limits";

    private readonly Harness _h = new();

    private static GitBranch Local(string name, string? upstream = null, bool current = false, string? worktree = null) =>
        new(name, "refs/heads/" + name, "1111111111111111") { Upstream = upstream, IsCurrent = current, WorktreePath = worktree };

    private static GitBranch Remote(string name) =>
        new(name, "refs/remotes/" + name, "2222222222222222") { IsRemote = true, Remote = "origin" };

    private async Task<OperationOutcome> CheckOutAsync(string localName = "feature/limits", params GitBranch[] branches)
    {
        _h.Git.Branches.AddRange([Local("main", current: true), Remote(RemoteBranch), .. branches]);
        var snapshot = await _h.OpenAAsync(Harness.Modified("a.txt"), Harness.Modified("b.txt"));
        return await _h.BranchChanges.CheckOutRemoteAsync(new CheckOutRemoteRequest(snapshot.Session.Id, snapshot.Revision, RemoteBranch, localName));
    }

    [Fact]
    public async Task A_free_name_creates_the_tracking_branch_and_says_the_changes_came_along()
    {
        var outcome = await CheckOutAsync();

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal([("feature/limits", RemoteBranch)], _h.Git.CheckOutRemoteCalls);
        Assert.Equal("Created feature/limits from origin/feature/limits and switched to it · your 2 changes came with you", outcome.Message);
    }

    [Fact]
    public async Task The_typed_name_is_trimmed()
    {
        await CheckOutAsync("  limits  ");

        Assert.Equal([("limits", RemoteBranch)], _h.Git.CheckOutRemoteCalls);
    }

    [Fact]
    public async Task A_local_branch_that_tracks_it_is_switched_to_and_nothing_is_created()
    {
        var outcome = await CheckOutAsync(branches: Local("limits", upstream: RemoteBranch));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal(["limits"], _h.Git.SwitchCalls);
        Assert.Empty(_h.Git.CheckOutRemoteCalls);
    }

    [Fact]
    public async Task A_tracking_branch_held_by_another_worktree_is_refused_with_its_path()
    {
        var outcome = await CheckOutAsync(branches: Local("limits", upstream: RemoteBranch, worktree: @"C:\src\limits"));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains(@"another worktree (C:\src\limits)", outcome.Message);
        Assert.Empty(_h.Git.SwitchCalls);
    }

    [Fact]
    public async Task A_taken_name_is_refused()
    {
        var outcome = await CheckOutAsync(branches: Local("feature/limits", upstream: "origin/other"));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal("A branch named 'feature/limits' already exists. Choose another name; nothing was changed.", outcome.Message);
        Assert.Empty(_h.Git.CheckOutRemoteCalls);
    }

    [Fact]
    public async Task An_invalid_name_is_refused()
    {
        _h.Git.InvalidBranchNames.Add("bad..name");

        var outcome = await CheckOutAsync("bad..name");

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("is not a valid branch name", outcome.Message);
        Assert.Empty(_h.Git.CheckOutRemoteCalls);
    }

    [Fact]
    public async Task A_remote_branch_that_is_gone_is_refused()
    {
        _h.Git.Branches.Add(Local("main", current: true));
        var snapshot = await _h.OpenAAsync();

        var outcome = await _h.BranchChanges.CheckOutRemoteAsync(new CheckOutRemoteRequest(snapshot.Session.Id, snapshot.Revision, RemoteBranch, "feature/limits"));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal("origin/feature/limits no longer exists. Fetch to update the remote branches.", outcome.Message);
    }
}
