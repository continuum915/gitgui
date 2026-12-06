using GitGui.Application.Operations;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Open in History": loads History's pages until the commit appears, up to 2,000 commits (10
/// pages), then selects it. A commit the current branch's whole history doesn't have (a tag on another branch) is looked
/// for in All branches. Otherwise a warning toast says it is not in the first 2,000 commits.
/// </summary>
public sealed class HistoryReveal(HistoryViewModel history, IRepositorySessionService sessions, OperationStateViewModel state)
{
    public const int MaxPages = 10;

    /// <summary>Runs <see cref="RevealAsync"/> in the background; <paramref name="missing"/> runs when the commit was not found.</summary>
    public void Start(string commitId, Action missing) =>
        GitGui.App.Commands.Background.Run(async () =>
        {
            if (!await RevealAsync(commitId))
            {
                missing();
            }
        }, state.Report);

    /// <summary>Selects <paramref name="commitId"/> in History; returns false (after the toast) when it was not found.</summary>
    public async Task<bool> RevealAsync(string commitId)
    {
        // The commit may not match the filter: list everything again before looking.
        history.Filter.Reset();
        if (await FindAsync(commitId))
        {
            return true;
        }

        // The branch's whole history is listed and lacks it: it is on another branch.
        if (history.Filter.Branches.Value == GitGui.Domain.Git.HistoryBranches.All || history.HasMore)
        {
            state.Show(OperationOutcome.Rejected("Open in History", $"{Short(commitId)} is not in the first {Limit} commits of {Listed()}."));
            return false;
        }

        history.Filter.ShowAllBranches();
        if (await FindAsync(commitId))
        {
            return true;
        }

        var complete = !history.HasMore;
        history.Filter.Branches = HistoryBranchesOption.Current;
        state.Show(OperationOutcome.Rejected("Open in History", complete
            ? $"{Short(commitId)} is not on any branch, remote branch or tag."
            : $"{Short(commitId)} is not in the first {Limit} commits of all branches."));
        return false;
    }

    private static string Limit => (MaxPages * HistoryViewModel.PageSize).ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    private static string Short(string commitId) => commitId[..Math.Min(7, commitId.Length)];

    private string Listed() => history.Filter.Branches.Value == GitGui.Domain.Git.HistoryBranches.All ? "all branches"
        : sessions.Current?.Status.Branch is { IsDetached: false } current ? current.Head : "HEAD";

    private async Task<bool> FindAsync(string commitId)
    {
        await history.EnsureLoadedAsync();
        for (var page = 1; ; page++)
        {
            if (history.Commits.FirstOrDefault(row => row.Summary.Id == commitId) is { } row)
            {
                history.SelectedCommit = row;
                return true;
            }

            if (!history.HasMore || page >= MaxPages)
            {
                break;
            }

            await history.LoadMoreCommand.ExecuteAsync(null);
        }

        return false;
    }
}
