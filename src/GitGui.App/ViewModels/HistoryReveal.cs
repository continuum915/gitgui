using GitGui.Application.Operations;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Open in History": loads History's pages until the commit appears, up to 2,000 commits (10
/// pages), then selects it; otherwise a warning toast says it is not in the first 2,000 commits of the branch.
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

        var branch = sessions.Current?.Status.Branch is { IsDetached: false } current ? current.Head : "HEAD";
        var limit = (MaxPages * HistoryViewModel.PageSize).ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        state.Show(OperationOutcome.Rejected("Open in History", $"{commitId[..Math.Min(7, commitId.Length)]} is not in the first {limit} commits of {branch}."));
        return false;
    }
}
