using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary>Reading <c>git blame --porcelain</c> (probe-shaped output) and grouping it into runs.</summary>
public sealed class BlameParserTests
{
    private static readonly string Root = new('6', 40);
    private static readonly string Edit = new('1', 40);
    private static readonly string Side = new('8', 40);
    private static readonly string Zero = BlameCommit.UncommittedId;

    private static string Details(string author, long time, string summary, string tail) =>
        $"author {author}\nauthor-mail <t@e>\nauthor-time {time}\nauthor-tz -0500\ncommitter {author}\ncommitter-mail <t@e>\n" +
        $"committer-time {time}\ncommitter-tz -0500\nsummary {summary}\n{tail}";

    // Git 2.56's output for: root adds two lines, edit adds one, the root's line again (non-adjacent), then the working file.
    private static readonly string Probe =
        $"{Root} 1 1 2\n" + Details("T", 1795524763, "add", "boundary\nfilename a.txt\n") + "\ta\n" +
        $"{Root} 2 2\n\tb\n" +
        $"{Edit} 3 3 1\n" + Details("Zoë", 1795524800, "edit", $"previous {Root} a.txt\nfilename a.txt\n") + "\tc\r\n" +
        $"{Root} 3 4 1\n\tcafé ☕\n" +
        $"{Side} 4 5 1\n" + Details("T", 1795524900, "side edit", $"previous {Edit} old name.txt\nfilename dir/c d.txt\n") + "\t\tindented\n" +
        $"{Zero} 6 6 1\n" + Details("Not Committed Yet", 1795525035, "Version of dir/c d.txt from dir/c d.txt", $"previous {Side} dir/c d.txt\nfilename dir/c d.txt\n") + "\tnew\n";

    [Fact]
    public void Lines_carry_their_commit_and_original_number_and_text_survives_crlf_tabs_and_non_ascii()
    {
        var blame = BlameParser.Parse(Probe);

        Assert.Equal(BlameFileKind.Text, blame.Kind);
        Assert.Equal(6, blame.LineCount);
        Assert.Equal([Root, Root, Edit, Root, Side, Zero], blame.Lines.Select(l => l.CommitId));
        Assert.Equal([1, 2, 3, 4, 5, 6], blame.Lines.Select(l => l.Number));
        Assert.Equal([1, 2, 3, 3, 4, 6], blame.Lines.Select(l => l.OriginalNumber));
        Assert.Equal("a\nb\nc\ncafé ☕\n\tindented\nnew", blame.Text);
    }

    [Fact]
    public void Each_commit_is_read_once_with_previous_boundary_and_filename()
    {
        var commits = BlameParser.Parse(Probe).Commits;

        Assert.Equal(4, commits.Count);
        var root = commits[Root];
        Assert.True(root.IsBoundary);
        Assert.False(root.HasPrevious);
        Assert.Equal("add", root.Summary);
        Assert.Equal(new DateTimeOffset(2026, 11, 24, 7, 52, 43, TimeSpan.FromHours(-5)), root.AuthorTime);

        var edit = commits[Edit];
        Assert.Equal("Zoë", edit.Author);
        Assert.Equal((Root, "a.txt"), (edit.PreviousId, edit.PreviousPath));
        Assert.False(edit.IsBoundary);

        var side = commits[Side];
        Assert.Equal("dir/c d.txt", side.Path);
        Assert.Equal("old name.txt", side.PreviousPath);

        Assert.True(commits[Zero].IsUncommitted);
        Assert.Equal("Not Committed Yet", commits[Zero].Author);
        Assert.False(side.IsUncommitted);
    }

    [Fact]
    public void Empty_output_is_an_empty_file() => Assert.Empty(BlameParser.Parse(string.Empty).Lines);

    [Fact]
    public void A_line_without_a_header_is_a_format_error() =>
        Assert.Throws<FormatException>(() => BlameParser.Parse($"{Root} x 1 1\n\ta\n"));

    [Fact]
    public void Runs_group_consecutive_lines_of_one_commit()
    {
        var runs = BlameRuns.Of(BlameParser.Parse(Probe).Lines);

        Assert.Equal(
            [new BlameRun(1, 2, Root), new BlameRun(3, 1, Edit), new BlameRun(4, 1, Root), new BlameRun(5, 1, Side), new BlameRun(6, 1, Zero)],
            runs);
        Assert.Equal(2, runs[0].End);
        Assert.Empty(BlameRuns.Of([]));
    }

    [Fact]
    public void Age_ranks_go_from_uncommitted_and_newest_to_oldest_with_ties_sharing_a_rank()
    {
        var commits = BlameParser.Parse(Probe).Commits.Values.ToList();
        commits.Add(commits.Single(c => c.Id == Edit) with { Id = new string('e', 40) });

        var ranks = BlameRuns.AgeRanks(commits);

        Assert.Equal(0, ranks[Zero]);
        Assert.Equal(1, ranks[Side]);
        Assert.Equal(2, ranks[Edit]);
        Assert.Equal(2, ranks[new string('e', 40)]);
        Assert.Equal(3, ranks[Root]);
        Assert.Equal(0, BlameRuns.Age(0, 4));
        Assert.Equal(1, BlameRuns.Age(3, 4));
        Assert.Equal(0, BlameRuns.Age(0, 1));
    }

    [Fact]
    public void The_kinds_without_lines_are_empty()
    {
        Assert.Equal(BlameFileKind.Binary, BlameFile.Binary.Kind);
        Assert.Equal(BlameFileKind.Missing, BlameFile.Missing.Kind);
        Assert.Equal(25_000, BlameFile.TooLarge(25_000).LineCount);
        Assert.Empty(BlameFile.TooLarge(null).Lines);
    }
}
