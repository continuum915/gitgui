using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary>Shaping the reset preview, the Undo command and the backup message.</summary>
public sealed class ResetPreviewTests
{
    private const string A = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string B = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private static string Record(string id, string subject) => $"{id}\u001f{subject}\0";

    [Fact]
    public void Leaving_commits_keep_gits_order_and_whole_subjects()
    {
        var leaving = ResetPreviewReader.ParseLeaving(Record(B, "Fix \u001f odd subject") + "\n" + Record(A, string.Empty));

        Assert.Equal([new RebaseCommit(B, "Fix \u001f odd subject"), new RebaseCommit(A, string.Empty)], leaving);
    }

    [Fact]
    public void Leaving_commits_are_capped_at_fifty()
    {
        var output = string.Concat(Enumerable.Range(0, 60).Select(index => Record($"{index:x40}", $"commit {index}")));

        var leaving = ResetPreviewReader.ParseLeaving(output);

        Assert.Equal(50, leaving.Count);
        Assert.Equal(("commit 0", "commit 49"), (leaving[0].Subject, leaving[^1].Subject));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    public void No_leaving_commits_is_an_empty_list(string output) => Assert.Empty(ResetPreviewReader.ParseLeaving(output));

    [Fact]
    public void A_record_without_a_subject_field_is_unexpected() =>
        Assert.Throws<FormatException>(() => ResetPreviewReader.ParseLeaving(A + "\0"));

    [Fact]
    public void Paths_from_several_lists_are_merged_sorted_and_unique()
    {
        var paths = ResetPreviewReader.ParsePaths("src/b.cs\0README.md\0", "README.md\0a b.txt\0", string.Empty);

        Assert.Equal(["README.md", "a b.txt", "src/b.cs"], paths);
    }

    [Theory]
    [InlineData("refs/remotes/origin/main", "origin/main")]
    [InlineData("refs/heads/base", "base")]
    [InlineData("refs/other/x", "refs/other/x")]
    [InlineData(null, null)]
    public void The_upstream_is_named_as_people_say_it(string? fullRef, string? expected) =>
        Assert.Equal(expected, ResetPreviewReader.UpstreamName(fullRef));

    [Theory]
    [InlineData(ResetMode.Soft, "--soft")]
    [InlineData(ResetMode.Mixed, "--mixed")]
    public void Undo_resets_back_to_the_old_head_in_the_same_mode(ResetMode mode, string flag)
    {
        var arguments = CommitActionCommand.UndoReset(new ResetRequest(A, mode, false), new ResetResult(B, null));

        Assert.Equal($"reset {flag} {B}", string.Join(' ', arguments));
    }

    [Fact]
    public void A_hard_reset_is_not_undone_by_undo() =>
        Assert.Throws<ArgumentException>(() => CommitActionCommand.UndoReset(new ResetRequest(A, ResetMode.Hard, true), new ResetResult(B, "stash@{0}")));

    [Fact]
    public void Reset_refuses_a_target_that_is_not_a_commit_id() =>
        Assert.Throws<ArgumentException>(() => CommitActionCommand.Reset(new ResetRequest("HEAD~1", ResetMode.Mixed, false)));

    [Fact]
    public void The_backup_names_the_short_target() =>
        Assert.Equal("GitGui backup before reset to aaaaaaa", CommitActionCommand.ResetBackupMessage(A));
}
