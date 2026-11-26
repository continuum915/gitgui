using GitGui.Domain.Git;

namespace GitGui.UnitTests;

public sealed class GitVersionTests
{
    [Theory]
    [InlineData("2.45.1.windows.1", 2, 45, 1)]
    [InlineData("2.56.0.windows.4", 2, 56, 0)]
    [InlineData("2.39.5 (Apple Git-154)", 2, 39, 5)]
    [InlineData("2.23", 2, 23, 0)]
    [InlineData("  2.30.2\n", 2, 30, 2)]
    public void Parses_real_world_version_text(string text, int major, int minor, int patch) =>
        Assert.Equal(new GitVersion(major, minor, patch), GitVersion.TryParse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown")]
    [InlineData("2")]
    [InlineData("x.y.z")]
    public void Unreadable_text_is_not_a_version(string? text) =>
        Assert.Null(GitVersion.TryParse(text));

    [Fact]
    public void Compares_numerically_not_textually() =>
        Assert.True(new GitVersion(2, 9, 0).CompareTo(new GitVersion(2, 23, 0)) < 0);

    [Fact]
    public void Older_git_warns_with_both_versions()
    {
        var warning = GitVersion.WarningFor("2.20.1.windows.1");

        Assert.NotNull(warning);
        Assert.Contains("2.20.1", warning);
        Assert.Contains("2.23.0", warning);
    }

    [Theory]
    [InlineData("2.23.0")]
    [InlineData("2.56.0.windows.4")]
    [InlineData("unknown")]
    [InlineData(null)]
    public void Supported_or_unreadable_git_does_not_warn(string? text) =>
        Assert.Null(GitVersion.WarningFor(text));
}
