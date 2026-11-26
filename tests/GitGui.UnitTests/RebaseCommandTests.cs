using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary>The rebase command, version-dependent features and rebase text reading.</summary>
public sealed class RebaseCommandTests
{
    [Fact]
    public void Every_config_sensitive_flag_is_explicit()
    {
        Assert.Equal(
            "rebase --merge --no-rebase-merges --no-update-refs --no-autosquash --no-autostash main",
            string.Join(' ', RebaseCommand.Arguments(new RebaseRequest("refs/heads/main", false), "main")));
        Assert.Equal(
            "rebase --merge --no-rebase-merges --no-update-refs --no-autosquash --autostash refs/heads/main",
            string.Join(' ', RebaseCommand.Arguments(new RebaseRequest("refs/heads/main", true))));
    }

    [Fact]
    public void Update_refs_is_left_out_before_git_2_38()
    {
        var arguments = RebaseCommand.Arguments(new RebaseRequest("refs/heads/main", false), "main", canUpdateRefs: false);

        Assert.DoesNotContain("--no-update-refs", arguments);
        Assert.False(GitRebaseSupport.CanUpdateRefs("2.37.1"));
        Assert.True(GitRebaseSupport.CanUpdateRefs("2.38.0.windows.1"));
    }

    [Theory]
    [InlineData("2.39.2", false)]
    [InlineData("2.40.0", true)]
    [InlineData("2.56.0.windows.4", true)]
    [InlineData(null, true)]
    public void The_conflict_preview_needs_git_2_40(string? version, bool expected) =>
        Assert.Equal(expected, GitRebaseSupport.CanPreviewConflicts(version));

    [Fact]
    public void Commits_marked_equivalent_are_counted_as_dropped_and_the_rest_listed_in_order()
    {
        var output = ">\0aaaaaaaaaa\0first\n=\0bbbbbbbbbb\0already there\r\n>\0cccccccccc\0third\n\n";

        var (commits, dropped) = RebaseText.ParseCommits(output);

        Assert.Equal(1, dropped);
        Assert.Equal(["aaaaaaaaaa", "cccccccccc"], commits.Select(commit => commit.Id));
        Assert.Equal("first", commits[0].Subject);
        Assert.Equal("aaaaaaa", commits[0].ShortId);
    }

    [Theory]
    [InlineData("error: Your local changes to the following files would be overwritten by checkout", "would overwrite uncommitted changes")]
    [InlineData("error: Committing is not possible because you have unmerged files.", "still have conflicts")]
    [InlineData("error: cannot rebase: You have unstaged changes.", "unstaged changes")]
    [InlineData("fatal: something else", "see the details")]
    public void Refusals_are_explained_and_always_marked_as_refusals(string stderr, string expected)
    {
        var refusal = RebaseText.Refusal(new GitCommandResult(1, string.Empty, stderr), "continue the rebase");

        Assert.True(refusal.IsRefusal);
        Assert.Contains(expected, refusal.Message, StringComparison.Ordinal);
        Assert.StartsWith("Git did not continue the rebase", refusal.Message, StringComparison.Ordinal);
    }
}
