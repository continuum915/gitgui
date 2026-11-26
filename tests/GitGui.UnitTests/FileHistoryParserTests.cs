using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary>The domain records and reading <c>git log --follow -z --name-status</c> per record.</summary>
public sealed class FileHistoryParserTests
{
    private const char F = '\u001f';

    private static string Summary(string id, string subject, string parents = "", string refs = "") =>
        $"{id}{F}Test User{F}2026-11-24T07:52:44-05:00{F}{parents}{F}{refs}{F}{subject}";

    private static readonly string A = new('a', 40);
    private static readonly string B = new('b', 40);
    private static readonly string C = new('c', 40);
    private static readonly string D = new('d', 40);

    [Fact]
    public void Each_record_carries_the_files_path_and_state_in_that_commit()
    {
        // Shape probed on Git 2.56: summary NUL, newline, status NUL, path(s) NUL.
        var output =
            Summary(A, "move", B, "HEAD -> refs/heads/main") + "\0\nR100\0b.txt\0dir/c d.txt\0" +
            Summary(B, "merge", $"{C} {D}") + "\0\nM\0b.txt\0" +
            Summary(C, "copy", D) + "\0\nC090\0a.txt\0b.txt\0" +
            Summary(D, "add") + "\0\nA\0a.txt\0";

        var revisions = FileHistoryParser.Parse(output);

        Assert.Equal(["move", "merge", "copy", "add"], revisions.Select(r => r.Commit.Subject));
        Assert.Equal(new GitCommitFile("dir/c d.txt", "b.txt", GitFileState.Renamed), revisions[0].File);
        Assert.Equal("main", Assert.Single(revisions[0].Commit.Refs).Name);
        Assert.True(revisions[1].Commit.IsMerge);
        Assert.Equal(new GitCommitFile("b.txt", null, GitFileState.Modified), revisions[1].File);
        Assert.Equal(new GitCommitFile("b.txt", "a.txt", GitFileState.Copied), revisions[2].File);
        Assert.Equal(new GitCommitFile("a.txt", null, GitFileState.Added), revisions[3].File);
        Assert.True(revisions[3].Commit.IsRoot);
    }

    [Fact]
    public void A_deleted_file_and_a_non_ascii_path_with_spaces_parse()
    {
        var output = Summary(A, "drop", B) + "\0\nD\0café ☕/a b.txt\0";

        var revision = Assert.Single(FileHistoryParser.Parse(output));

        Assert.Equal(new GitCommitFile("café ☕/a b.txt", null, GitFileState.Deleted), revision.File);
    }

    [Fact]
    public void Empty_output_is_an_empty_history() => Assert.Empty(FileHistoryParser.Parse(string.Empty));

    [Fact]
    public void A_record_cut_short_is_a_format_error() =>
        Assert.Throws<FormatException>(() => FileHistoryParser.Parse(Summary(A, "move", B) + "\0\nR100\0b.txt"));

    [Fact]
    public void Tracked_files_are_one_path_per_nul() =>
        Assert.Equal(["a b.txt", "src/ü.cs"], FileHistoryParser.ParseFiles("a b.txt\0src/ü.cs\0"));

    [Fact]
    public void A_start_is_head_or_a_hexadecimal_commit_id()
    {
        Assert.True(FileHistoryStart.Head.IsHead);
        Assert.Equal("HEAD", FileHistoryStart.Head.Revision);
        Assert.Equal(A, FileHistoryStart.At(A).Revision);
        Assert.False(FileHistoryStart.At(A).IsHead);
        Assert.Equal(FileHistoryStart.At(A), FileHistoryStart.At(A));
        Assert.Throws<ArgumentException>(() => FileHistoryStart.At("HEAD~1"));
        Assert.Throws<ArgumentException>(() => FileHistoryStart.At("--all"));
        Assert.Throws<ArgumentException>(() => FileHistoryStart.At("abc"));
    }

    [Fact]
    public void An_empty_page_has_no_more() => Assert.False(FileHistoryPage.Empty.HasMore);
}
