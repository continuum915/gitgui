using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary>Reading <c>git stash list</c> and Git's stash subjects.</summary>
public sealed class StashParserTests
{
    [Theory]
    [InlineData("WIP on main: 1a2b3c4 Fix login", "main", "WIP on main")]
    [InlineData("On feature/x: half-done: really", "feature/x", "half-done: really")]
    [InlineData("WIP on (no branch): 1a2b3c4 Detached", null, "WIP on (no branch)")]
    [InlineData("On (no branch): note", null, "note")]
    [InlineData(GitStash.BackupMessage, null, GitStash.BackupMessage)]
    [InlineData("On main: ", "main", "On main: ")]
    [InlineData("Online notes", null, "Online notes")]
    public void Subjects_give_the_branch_and_a_short_message(string subject, string? branch, string message) =>
        Assert.Equal((branch, message), StashParser.ParseSubject(subject));

    [Fact]
    public void The_list_is_numbered_newest_first_with_parents_and_dates()
    {
        const string output =
            "aaa\u001fp1 p2 p3\u001f1700000000\u001fOn main: with untracked\0" +
            "\nbbb\u001fp1 p2\u001f1600000000\u001fWIP on dev: 123 subject\0";

        var stashes = StashParser.ParseList(output);

        Assert.Equal(2, stashes.Count);
        Assert.Equal((0, "aaa", "stash@{0}", "with untracked", "p3"), (stashes[0].Index, stashes[0].Id, stashes[0].Ref, stashes[0].Message, stashes[0].UntrackedId));
        Assert.Equal((1, "dev", (string?)null), (stashes[1].Index, stashes[1].Branch, stashes[1].UntrackedId));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1600000000), stashes[1].Date);
    }

    [Fact]
    public void Empty_output_is_an_empty_list() => Assert.Empty(StashParser.ParseList(string.Empty));

    [Fact]
    public void A_short_record_is_a_format_error() => Assert.Throws<FormatException>(() => StashParser.ParseList("aaa\u001fp1\0"));
}
