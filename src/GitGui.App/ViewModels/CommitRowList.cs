using System.Collections.ObjectModel;
using GitGui.App.Graph;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>History's rows. Each page continues the graph from the previous one, so earlier rows keep their lanes; clearing starts it again.</summary>
public sealed class CommitRowList : ObservableCollection<CommitRowViewModel>
{
    private CommitGraphBuilder _graph = new();

    public void Append(IReadOnlyList<GitCommitSummary> page)
    {
        var now = DateTimeOffset.Now;
        foreach (var (commit, graph) in page.Zip(_graph.Add(page)))
        {
            Add(new CommitRowViewModel(commit, now) { Graph = graph });
        }
    }

    protected override void ClearItems()
    {
        base.ClearItems();
        _graph = new CommitGraphBuilder();
    }
}
