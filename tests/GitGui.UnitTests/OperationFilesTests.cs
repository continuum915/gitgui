using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary>Reading Git's operation state files.</summary>
public sealed class OperationFilesTests
{
    [Theory]
    [InlineData("Merge branch 'feature'\n\n# Conflicts:\n#\ta.txt\n", "feature")]
    [InlineData("Merge branch 'team/fix' into main\r\n", "team/fix")]
    [InlineData("Merge remote-tracking branch 'origin/main'", "origin/main")]
    [InlineData("Merge tag 'v2.4.0'", "v2.4.0")]
    [InlineData("Merge commit 'a1b2c3d'", "a1b2c3d")]
    [InlineData("My own message", null)]
    [InlineData(null, null)]
    public void The_merge_source_comes_from_the_first_line(string? message, string? expected) =>
        Assert.Equal(expected, OperationFiles.MergeSource(message));

    [Theory]
    [InlineData("refs/heads/feature/x\n", "feature/x")]
    [InlineData("detached HEAD\n", null)]
    [InlineData(null, null)]
    public void A_rebase_head_name_becomes_a_branch(string? headName, string? expected) =>
        Assert.Equal(expected, OperationFiles.BranchName(headName));

    [Theory]
    [InlineData("remotes/origin/main\n", "origin/main")]
    [InlineData("main~2", "main~2")]
    [InlineData("undefined", null)]
    [InlineData("", null)]
    public void Name_rev_output_becomes_a_ref_the_user_knows(string output, string? expected) =>
        Assert.Equal(expected, OperationFiles.RefName(output));

    [Fact]
    public void Numbers_and_short_ids_tolerate_missing_files()
    {
        Assert.Equal(3, OperationFiles.Number("3\n"));
        Assert.Equal(0, OperationFiles.Number(null));
        Assert.Equal(0, OperationFiles.Number("x"));
        Assert.Equal("a1b2c3d", OperationFiles.ShortId("a1b2c3d4e5f6\n"));
        Assert.Null(OperationFiles.ShortId(null));
    }

    [Theory]
    [InlineData(GitOperationKind.Merge, "A merge")]
    [InlineData(GitOperationKind.CherryPick, "A cherry-pick")]
    [InlineData(GitOperationKind.Revert, "A revert")]
    public void Operation_names_read_as_words(GitOperationKind kind, string expected) =>
        Assert.Equal(expected, kind.WithArticle());
}
