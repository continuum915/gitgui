using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary>The merge command, version-dependent features and merge text reading.</summary>
public sealed class MergeCommandTests
{
    private static string Command(MergeMode mode, bool autoStash = false, bool canAutostash = true) =>
        string.Join(' ', MergeCommand.Arguments(new MergeRequest("refs/heads/feature", mode, autoStash), canAutostash));

    [Theory]
    [InlineData(MergeMode.Default, "merge --ff --no-autostash --no-edit -- refs/heads/feature")]
    [InlineData(MergeMode.NoFastForward, "merge --no-ff --no-autostash --no-edit -- refs/heads/feature")]
    [InlineData(MergeMode.Squash, "merge --squash --no-autostash --no-edit -- refs/heads/feature")]
    [InlineData(MergeMode.FastForwardOnly, "merge --ff-only --no-autostash --no-edit -- refs/heads/feature")]
    public void Each_mode_has_an_explicit_flag(MergeMode mode, string expected) =>
        Assert.Equal(expected, Command(mode));

    [Fact]
    public void Autostash_is_explicit_when_supported_and_left_out_when_not()
    {
        Assert.Equal("merge --ff --autostash --no-edit -- refs/heads/feature", Command(MergeMode.Default, autoStash: true));
        Assert.Equal("merge --ff --no-edit -- refs/heads/feature", Command(MergeMode.Default, autoStash: true, canAutostash: false));
    }

    [Theory]
    [InlineData("refs/heads/feature", "feature")]
    [InlineData("refs/heads/team/fix", "team/fix")]
    [InlineData("refs/remotes/origin/main", "origin/main")]
    [InlineData("refs/heads/-x", null)]
    [InlineData("refs/tags/v1", null)]
    [InlineData("refs/heads/", null)]
    public void Short_names_are_offered_for_branches_only(string fullRef, string? expected) =>
        Assert.Equal(expected, MergeCommand.ShortName(fullRef));

    [Fact]
    public void The_command_uses_the_source_argument_when_given() =>
        Assert.EndsWith(
            "-- feature",
            string.Join(' ', MergeCommand.Arguments(new MergeRequest("refs/heads/feature", MergeMode.Default, false), true, "feature")));

    [Theory]
    [InlineData("2.56.0.windows.4", true, true)]
    [InlineData("2.38.0", true, true)]
    [InlineData("2.37.9", false, true)]
    [InlineData("2.27.0", false, true)]
    [InlineData("2.26.2", false, false)]
    [InlineData("not a version", true, true)]
    [InlineData(null, true, true)]
    public void Features_follow_the_git_version(string? version, bool preview, bool autostash)
    {
        Assert.Equal(preview, GitMergeSupport.CanPreviewConflicts(version));
        Assert.Equal(autostash, GitMergeSupport.CanAutostash(version));
    }

    [Fact]
    public void Merge_tree_output_lists_each_conflicted_path_once()
    {
        var output = "6bc71d6fb4b8244dab2ae699a2c00362d6b0dfc4\0a.txt\0a.txt\0dir/b c.txt\0";

        Assert.Equal(["a.txt", "dir/b c.txt"], MergeText.ConflictPaths(output));
        Assert.Empty(MergeText.ConflictPaths("6bc71d6fb4b8244dab2ae699a2c00362d6b0dfc4\0"));
    }

    [Fact]
    public void Comment_lines_and_trailing_blanks_are_dropped_from_a_prepared_message()
    {
        var text = "Merge branch 'feature'\r\n\r\n# Conflicts:\r\n#\tREADME.md\r\n";

        Assert.Equal("Merge branch 'feature'", MergeText.WithoutComments(text, '#'));
        Assert.Null(MergeText.WithoutComments("# only comments\n", '#'));
        Assert.Equal("keep # this", MergeText.WithoutComments("keep # this\n; dropped\n", ';'));
    }

    [Theory]
    [InlineData(";\n", ';')]
    [InlineData("", '#')]
    [InlineData("auto\n", '#')]
    public void The_comment_character_comes_from_config_when_it_is_one_character(string configured, char expected) =>
        Assert.Equal(expected, MergeText.CommentChar(configured));

    [Theory]
    [InlineData("error: Your local changes to the following files would be overwritten by merge:", true)]
    [InlineData("fatal: Not possible to fast-forward, aborting.", true)]
    [InlineData("fatal: refusing to merge unrelated histories", true)]
    [InlineData("fatal: something else entirely", false)]
    public void Known_refusals_are_warnings_and_anything_else_is_an_error(string stderr, bool isRefusal)
    {
        var exception = MergeText.Refusal(new GitCommandResult(128, string.Empty, stderr));

        Assert.Equal(isRefusal, exception.IsRefusal);
        Assert.Contains("Nothing was changed", exception.Message);
    }
}
