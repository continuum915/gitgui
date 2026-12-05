using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary>Reading <c>git for-each-ref refs/tags</c>.</summary>
public sealed class TagParserTests
{
    [Fact]
    public void Annotated_tags_point_at_their_commit_and_lightweight_tags_at_theirs()
    {
        const string output =
            "v2.0\0tag\0c2c2c2c2c2\0commit\0t2t2t2t2t2\02026-11-30T10:00:00+01:00\n" +
            "v1.0\0commit\0\0\0c1c1c1c1c1\02026-10-01T09:00:00+00:00\n";

        var tags = TagParser.Parse(output);

        Assert.Equal(2, tags.Count);
        Assert.Equal(("v2.0", "c2c2c2c2c2", true), (tags[0].Name, tags[0].CommitId, tags[0].IsAnnotated));
        Assert.Equal(("v1.0", "c1c1c1c1c1", false), (tags[1].Name, tags[1].CommitId, tags[1].IsAnnotated));
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.FromHours(1)), tags[0].Date);
        Assert.Equal("refs/tags/v1.0", tags[1].Ref);
    }

    [Fact]
    public void Tags_on_trees_or_blobs_and_broken_lines_are_left_out()
    {
        const string output =
            "tree-tag\0tree\0\0\0aaaa\02026-01-01T00:00:00+00:00\n" +
            "annotated-blob\0tag\0bbbb\0blob\0cccc\02026-01-01T00:00:00+00:00\n" +
            "broken\0commit\n" +
            "ok\0commit\0\0\0dddd\0\r\n";

        var tag = Assert.Single(TagParser.Parse(output));

        Assert.Equal(("ok", "dddd", null), (tag.Name, tag.CommitId, tag.Date));
    }
}
