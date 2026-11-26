using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

public sealed class BranchesViewModelTests
{
    private readonly Ui _ui = new();

    // These tests count the picker's own reads; the sidebar keeps its lists loaded separately, so it is switched off here.
    public BranchesViewModelTests() => _ui.SidebarLists.IsActive = false;

    private static GitBranch Branch(string name, bool current = false, bool remote = false) =>
        new(name, (remote ? "refs/remotes/" : "refs/heads/") + name, "1234567890abcdef")
        {
            IsRemote = remote,
            IsCurrent = current,
            TipSubject = $"tip of {name}"
        };

    private async Task OpenAsync(params GitBranch[] branches)
    {
        _ui.H.Git.Branches.AddRange(branches);
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status());
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
    }

    [Fact]
    public async Task Nothing_is_read_until_the_picker_is_opened()
    {
        await OpenAsync(Branch("main", current: true));

        Assert.Equal(0, _ui.H.Git.BranchListCalls);
        Assert.Empty(_ui.Branches.Local);
    }

    [Fact]
    public async Task Opening_lists_local_branches_then_remote_branches()
    {
        await OpenAsync(Branch("main", current: true), Branch("topic"), Branch("origin/main", remote: true));

        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => _ui.Branches.Local.Count == 2);

        Assert.Equal(["main", "topic"], _ui.Branches.Local.Select(b => b.Name));
        Assert.True(_ui.Branches.Local[0].IsCurrent);
        Assert.Equal("origin/main", Assert.Single(_ui.Branches.Remote).Name);
        Assert.True(_ui.Branches.HasRemote);
        Assert.Null(_ui.Branches.Message);
        Assert.Equal("12345678  ·  tip of main", _ui.Branches.Local[0].Meta);
    }

    [Fact]
    public async Task Rows_describe_upstream_and_other_worktrees()
    {
        var tracked = Branch("main", current: true) with { Upstream = "origin/main", Ahead = 2, Behind = 1 };
        var elsewhere = Branch("wt") with { WorktreePath = @"C:\work\wt" };
        var gone = Branch("old") with { Upstream = "origin/old", UpstreamGone = true };
        await OpenAsync(tracked, elsewhere, gone, Branch("plain"));

        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => _ui.Branches.Local.Count == 4);

        var rows = _ui.Branches.Local.ToDictionary(r => r.Name);
        Assert.Equal("origin/main  ·  ahead 2, behind 1", rows["main"].Tracking);
        Assert.Equal("no upstream", rows["plain"].Tracking);
        Assert.Contains("no longer exists", rows["old"].Tracking);
        Assert.Equal(@"C:\work\wt", rows["wt"].Branch.WorktreePath);
        Assert.False(rows["plain"].Branch.IsCheckedOutElsewhere);
    }

    [Fact]
    public async Task An_unborn_repository_explains_there_are_no_branches()
    {
        await OpenAsync();

        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => _ui.Branches.Message is not null);

        Assert.Contains("first commit", _ui.Branches.Message);
    }

    [Fact]
    public async Task No_repository_explains_what_to_do()
    {
        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => _ui.Branches.Message is not null);

        Assert.Contains("Open a repository", _ui.Branches.Message);
    }

    [Fact]
    public async Task A_detached_head_is_noted()
    {
        _ui.H.Git.Branches.Add(Branch("main"));
        var status = Harness.Status();
        _ui.H.Git.AddRepository(Harness.RepoA, status with { Branch = status.Branch with { Head = "(detached)", HeadId = "h" } });
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);

        Assert.Contains("detached", _ui.Branches.Note);
    }

    [Fact]
    public async Task A_failed_load_is_explained_and_does_not_throw()
    {
        await OpenAsync(Branch("main", current: true));
        _ui.H.Git.BranchFailure = new InvalidOperationException("Unable to list the branches.");

        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => _ui.Branches.Message is not null);

        Assert.Contains("Could not load branches", _ui.Branches.Message);
        Assert.Empty(_ui.Branches.Local);
    }

    [Fact]
    public async Task A_snapshot_change_while_open_reloads_the_list()
    {
        await OpenAsync(Branch("main", current: true));
        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => _ui.Branches.Local.Count == 1);
        _ui.H.Git.Branches.Add(Branch("new-one"));
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("x.txt"));

        await _ui.Bar.RefreshCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Branches.Local.Count == 2);

        Assert.Contains(_ui.Branches.Local, b => b.Name == "new-one");
    }

    [Fact]
    public async Task A_snapshot_change_while_closed_does_not_read_but_opening_later_does()
    {
        await OpenAsync(Branch("main", current: true));
        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => _ui.Branches.Local.Count == 1);
        _ui.Branches.IsOpen = false;
        var calls = _ui.H.Git.BranchListCalls;
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("x.txt"));

        await _ui.Bar.RefreshCommand.ExecuteAsync(null);
        await Task.Delay(50);
        Assert.Equal(calls, _ui.H.Git.BranchListCalls);

        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => _ui.H.Git.BranchListCalls == calls + 1);
    }

    [Fact]
    public async Task A_result_that_arrives_after_the_repository_changed_is_dropped()
    {
        await OpenAsync(Branch("main", current: true));
        var gate = new TaskCompletionSource();
        _ui.H.Git.BranchHook = async _ => await gate.Task;

        _ui.Branches.IsOpen = true;
        await Ui.UntilAsync(() => _ui.H.Git.BranchListCalls == 1);
        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("x.txt"));
        _ui.H.Git.BranchHook = null;
        await _ui.Bar.RefreshCommand.ExecuteAsync(null);
        gate.SetResult();

        await Ui.UntilAsync(() => _ui.Branches.Local.Count == 1);
        Assert.Single(_ui.Branches.Local);
        Assert.Null(_ui.Branches.Message);
    }
}
