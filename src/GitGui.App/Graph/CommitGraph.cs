using GitGui.Domain.Git;

namespace GitGui.App.Graph;

/// <summary>
/// One line of a row's graph, in lane columns. A top edge runs from the row's top edge at <see cref="From"/> to the
/// middle at <see cref="To"/>; a bottom edge from the middle at <see cref="From"/> to the bottom at <see cref="To"/>.
/// From == To is a straight segment; otherwise it is a curve (a branch leaving or a merge arriving).
/// </summary>
public readonly record struct GraphEdge(int From, int To, int Color);

/// <summary>The graph for one history row: where the commit's dot is, its colour, and the line pieces around it.</summary>
public sealed record GraphRow(int Column, int Color, IReadOnlyList<GraphEdge> Top, IReadOnlyList<GraphEdge> Bottom)
{
    /// <summary>Columns used by this row, so a renderer can tell when lanes do not fit.</summary>
    public int Width => Top.Concat(Bottom).Select(edge => Math.Max(edge.From, edge.To)).Append(Column).Max() + 1;
}

/// <summary>
/// Lays out history in lanes, one commit at a time in display order (newest first). Each open lane waits for one
/// commit id: the commit takes the lane that waits for it (or a free one), lanes waiting for the same commit join it,
/// its first parent continues its lane, and any other parent joins the lane already waiting for it or opens a new one.
/// The state carries over between calls, so appending a page continues the earlier rows without changing them. A
/// parent that is not loaded yet simply keeps its lane open to the bottom of the last row.
/// </summary>
public sealed class CommitGraphBuilder
{
    /// <summary>Lane colours cycle through this many entries (accent → blue → amber).</summary>
    public const int ColorCount = 3;

    private readonly List<string?> _lanes = new();
    private readonly List<int> _colors = new();
    private int _nextColor;

    public IReadOnlyList<GraphRow> Add(IEnumerable<GitCommitSummary> commits) => commits.Select(Add).ToArray();

    public GraphRow Add(GitCommitSummary commit)
    {
        var column = _lanes.IndexOf(commit.Id);
        if (column < 0)
        {
            column = Open(null); // a branch tip nothing above points at
        }

        var top = new List<GraphEdge>();
        var passing = new List<int>();
        for (var lane = 0; lane < _lanes.Count; lane++)
        {
            ReadTop(commit.Id, column, lane, top, passing);
        }

        var color = _colors[column];
        _lanes[column] = null;
        var bottom = passing.Select(lane => new GraphEdge(lane, lane, _colors[lane])).ToList();
        for (var index = 0; index < commit.ParentIds.Count; index++)
        {
            bottom.Add(ConnectParent(commit.ParentIds[index], column, isFirst: index == 0));
        }

        TrimClosedLanes();
        return new GraphRow(column, color, top, bottom);
    }

    // Lines arriving from the row above: the commit's own lane and lanes that also wait for it end at the dot;
    // every other open lane passes straight through.
    private void ReadTop(string id, int column, int lane, List<GraphEdge> top, List<int> passing)
    {
        if (_lanes[lane] is null)
        {
            return;
        }

        if (_lanes[lane] == id)
        {
            top.Add(new GraphEdge(lane, column, _colors[lane]));
            _lanes[lane] = null;
        }
        else
        {
            top.Add(new GraphEdge(lane, lane, _colors[lane]));
            passing.Add(lane);
        }
    }

    // A parent already awaited by a lane is joined there; otherwise the first parent continues the commit's lane and
    // any other parent opens a new lane (a merged branch, drawn curving out of the dot).
    private GraphEdge ConnectParent(string parent, int column, bool isFirst)
    {
        var target = _lanes.IndexOf(parent);
        if (target < 0 && isFirst)
        {
            target = column;
            _lanes[column] = parent;
        }
        else if (target < 0)
        {
            target = Open(parent);
        }

        return new GraphEdge(column, target, _colors[target]);
    }

    // The first free column (or a new one), with the next colour.
    private int Open(string? waitsFor)
    {
        var lane = _lanes.IndexOf(null);
        if (lane < 0)
        {
            lane = _lanes.Count;
            _lanes.Add(null);
            _colors.Add(0);
        }

        _lanes[lane] = waitsFor;
        _colors[lane] = _nextColor++ % ColorCount;
        return lane;
    }

    private void TrimClosedLanes()
    {
        while (_lanes.Count > 0 && _lanes[^1] is null)
        {
            _lanes.RemoveAt(_lanes.Count - 1);
            _colors.RemoveAt(_colors.Count - 1);
        }
    }
}
