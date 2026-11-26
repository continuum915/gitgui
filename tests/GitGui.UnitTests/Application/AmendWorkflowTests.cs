using GitGui.Application.Commit;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>The commit workflow's amend checks and the last-commit read.</summary>
public sealed class AmendWorkflowTests
{
    private readonly Harness _h = new();

    private static CommitRequest Amend(RepositorySnapshot snapshot, string summary = "Fix rounding", string body = "") =>
        new(snapshot.Session.Id, snapshot.Revision, summary, body) { Amend = true };

    private static GitRepositoryStatus WithHead(GitRepositoryStatus status, bool unborn = false) =>
        status with { Branch = new GitRepositoryBranchStatus("main", null, 0, 0, unborn) { HeadId = unborn ? null : "a1b2c3d4e5f6" } };

    private async Task<RepositorySnapshot> OpenAsync(bool unborn = false, params GitFileStatus[] files)
    {
        _h.Git.AddRepository(Harness.RepoA, WithHead(Harness.Status(files), unborn));
        var outcome = await _h.Sessions.OpenAsync(Harness.RepoA);
        return outcome.Snapshot!;
    }

    [Fact]
    public async Task Nothing_staged_is_a_reword_and_the_message_names_the_old_and_new_commit()
    {
        var snapshot = await OpenAsync();

        var outcome = await _h.Commits.CommitAsync(Amend(snapshot, "  Fix rounding  ", "\nWhy\n"));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Amended a1b2c3d → e4f5a6b on main", outcome.Message);
        Assert.Equal((Harness.RepoA, "Fix rounding", "Why"), Assert.Single(_h.Git.AmendCalls));
        Assert.Empty(_h.Git.CommitCalls);
    }

    [Fact]
    public async Task An_unborn_branch_has_nothing_to_amend()
    {
        var snapshot = await OpenAsync(unborn: true, Harness.StagedModified("a.txt"));

        var outcome = await _h.Commits.CommitAsync(Amend(snapshot));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal("There is no commit to amend yet.", outcome.Message);
        Assert.Empty(_h.Git.AmendCalls);
    }

    [Theory]
    [InlineData("", "Enter a commit summary")]
    [InlineData("one\ntwo", "single line")]
    public async Task The_summary_rules_still_apply(string summary, string expected)
    {
        var snapshot = await OpenAsync();

        var outcome = await _h.Commits.CommitAsync(Amend(snapshot, summary));

        Assert.Contains(expected, outcome.Message);
        Assert.Empty(_h.Git.AmendCalls);
    }

    [Fact]
    public async Task Conflicts_refuse_an_amend()
    {
        var snapshot = await OpenAsync(false, Harness.File("a.txt", GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, unmerged: true));

        var outcome = await _h.Commits.CommitAsync(Amend(snapshot));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Empty(_h.Git.AmendCalls);
    }

    [Fact]
    public async Task The_amend_read_gives_the_last_commit_and_its_remote_branches()
    {
        var snapshot = await OpenAsync();
        _h.Git.RemoteBranchesWithHead.Add("origin/main");

        var info = await _h.Commits.LoadAmendAsync(snapshot);

        Assert.Equal(("a1b2c3d", "Fix rounding", true), (info!.Commit.ShortId, info.Commit.Summary, info.IsPushed));
        _h.Git.LastCommit = null;
        Assert.Null(await _h.Commits.LoadAmendAsync(snapshot));
    }

    [Theory]
    [InlineData("Summary\n\nBody line\n", "Summary", "Body line")]
    [InlineData("Only a summary\n", "Only a summary", "")]
    [InlineData("First\nsecond line\n\nmore", "First", "second line\n\nmore")]
    [InlineData("Windows\r\n\r\nBody\r\n", "Windows", "Body")]
    public void Messages_split_into_the_first_line_and_the_rest(string message, string summary, string body) =>
        Assert.Equal((summary, body), GitLastCommit.SplitMessage(message));
}
