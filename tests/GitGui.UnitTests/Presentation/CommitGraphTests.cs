using GitGui.App.Graph;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Presentation;

/// <summary>The history lane layout (pure).</summary>
public sealed class CommitGraphTests
{
    private static GitCommitSummary C(string id, params string[] parents) =>
        new(id, id, "Ann", DateTimeOffset.UnixEpoch, parents);

    // Compact text per row: "dot@column | top edges | bottom edges", an edge written from>to.
    private static string Show(GraphRow row) =>
        $"{row.Column} | {Edges(row.Top)} | {Edges(row.Bottom)}";

    private static string Edges(IEnumerable<GraphEdge> edges) => string.Join(" ", edges.Select(edge => $"{edge.From}>{edge.To}"));

    private static string[] Layout(params GitCommitSummary[] commits) =>
        new CommitGraphBuilder().Add(commits).Select(Show).ToArray();

    [Fact]
    public void Linear_history_stays_in_one_lane()
    {
        Assert.Equal(
            ["0 |  | 0>0", "0 | 0>0 | 0>0", "0 | 0>0 | "],
            Layout(C("c", "b"), C("b", "a"), C("a")));
    }

    [Fact]
    public void A_branch_and_its_merge_open_a_second_lane_and_join_back()
    {
        // m merges f into main; f and b both come from a.
        var rows = Layout(C("m", "b", "f"), C("f", "a"), C("b", "a"), C("a"));

        Assert.Equal(
            [
                "0 |  | 0>0 0>1",     // merge: first parent straight down, second curves out to lane 1
                "1 | 0>0 1>1 | 0>0 1>1", // f in lane 1; main passes through
                "0 | 0>0 1>1 | 1>1 0>1", // b: lane 1 still waits for a, so b's parent joins it
                "1 | 1>1 | ",           // a ends both lines
            ],
            rows);
    }

    [Fact]
    public void An_octopus_merge_opens_a_lane_per_extra_parent()
    {
        var rows = new CommitGraphBuilder().Add([C("o", "a", "b", "c"), C("c", "r"), C("b", "r"), C("a", "r"), C("r")]);

        Assert.Equal([0, 1, 2], rows[0].Bottom.Select(edge => edge.To));
        Assert.Equal(2, rows[1].Column);
        Assert.Equal(1, rows[2].Column);
        Assert.Equal(0, rows[3].Column);
        // b and a find r already awaited (by c's lane), so they curve into it at once rather than running to the root.
        Assert.Contains(new GraphEdge(1, 2, rows[2].Bottom[^1].Color), rows[2].Bottom);
        Assert.Contains(rows[3].Bottom, edge => edge is { From: 0, To: 2 });
        Assert.Equal(2, Assert.Single(rows[4].Top).To);
        AssertConnected(rows);
    }

    [Fact]
    public void A_criss_cross_merge_keeps_every_line_connected()
    {
        // x and y each merge the other's parent: x = (p, q), y = (q, p).
        var rows = new CommitGraphBuilder().Add([C("x", "p", "q"), C("y", "q", "p"), C("q", "r"), C("p", "r"), C("r")]);

        AssertConnected(rows);
        Assert.Empty(rows[^1].Bottom);
    }

    [Fact]
    public void Parents_that_are_not_loaded_yet_keep_their_lanes_open_and_the_next_page_continues_them()
    {
        var builder = new CommitGraphBuilder();
        var first = builder.Add([C("m", "b", "f"), C("b", "a")]);

        // Both of m's lines still run off the bottom of the page, waiting for f and a.
        Assert.Equal(["0>0", "1>1"], first[^1].Bottom.Select(edge => $"{edge.From}>{edge.To}").OrderBy(text => text));

        var next = builder.Add([C("f", "a"), C("a")]);
        Assert.Equal(1, next[0].Column); // f arrives in the lane that waited for it
        AssertConnected([.. first, .. next]);
        Assert.Equal(Layout(C("m", "b", "f"), C("b", "a"), C("f", "a"), C("a")), first.Concat(next).Select(Show));
    }

    [Fact]
    public void Other_branch_tips_open_a_lane_join_the_awaited_parent_and_colours_cycle()
    {
        var rows = new CommitGraphBuilder().Add([C("t1", "a"), C("t2", "a"), C("t3", "a"), C("t4", "a"), C("a")]);

        // Each later tip gets the free lane 1 and curves straight into lane 0, which already waits for a.
        Assert.Equal([0, 1, 1, 1], rows.Take(4).Select(row => row.Column));
        Assert.All(rows.Skip(1).Take(3), row => Assert.Contains(row.Bottom, edge => edge is { From: 1, To: 0 }));
        Assert.Equal([0, 1, 2, 0], rows.Take(4).Select(row => row.Color)); // accent, blue, amber, accent again
        AssertConnected(rows);
    }

    [Fact]
    public void Freed_lanes_are_reused_and_trailing_ones_closed()
    {
        var rows = new CommitGraphBuilder().Add([C("m", "b", "f"), C("f", "b"), C("b", "a"), C("n", "a"), C("a")]);

        Assert.Equal(0, rows[2].Column);   // b, after f rejoined lane 0
        Assert.Equal(1, rows[3].Column);   // n reuses the freed lane 1
        Assert.Equal(2, rows[3].Width);
    }

    // Every line leaving a row's bottom at column k arrives at the next row's top at column k, and the other way round.
    private static void AssertConnected(IReadOnlyList<GraphRow> rows)
    {
        for (var i = 0; i + 1 < rows.Count; i++)
        {
            var leaving = rows[i].Bottom.Select(edge => edge.To).Distinct().OrderBy(x => x);
            var arriving = rows[i + 1].Top.Select(edge => edge.From).Distinct().OrderBy(x => x);
            Assert.Equal(leaving, arriving);
        }
    }
}
