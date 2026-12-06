using GitGui.Application.History;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Open in History": loads History's pages until the commit appears, up to 2,000 commits (10
/// pages), then selects it. A commit the current branch's whole history doesn't have (a tag on another branch) is looked
/// for in All branches. Otherwise a warning toast says it is not in the first 2,000 commits. Also selects a commit id
/// pasted into the filter box.
/// </summary>
public sealed class HistoryReveal
{
    public const int MaxPages = 10;

    private readonly HistoryViewModel _history;
    private readonly IHistoryWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;

    public HistoryReveal(HistoryViewModel history, IHistoryWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state)
    {
        (_history, _workflow, _sessions, _state) = (history, workflow, sessions, state);
        history.Filter.Jump = JumpAsync;
    }

    /// <summary>
    /// The filter box holds <paramref name="text"/>: when it is a commit id (4 to 40 hex characters) that names a commit, selects
    /// that commit and returns true. Hex that names no commit returns false, to be searched for as words.
    /// </summary>
    public async Task<bool> JumpAsync(string text, CancellationToken token)
    {
        if (!HistoryFilterText.IsCommitId(text) || _workflow.CurrentScope is not { } scope)
        {
            return false;
        }

        try
        {
            if (await _workflow.ResolveCommitAsync(scope, text.Trim(), token) is not { } id)
            {
                return false;
            }

            if (!token.IsCancellationRequested)
            {
                Start(id, () => { });
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            return true; // newer text replaced it
        }
    }

    /// <summary>Runs <see cref="RevealAsync"/> in the background; <paramref name="missing"/> runs when the commit was not found.</summary>
    public void Start(string commitId, Action missing) =>
        GitGui.App.Commands.Background.Run(async () =>
        {
            if (!await RevealAsync(commitId))
            {
                missing();
            }
        }, _state.Report);

    /// <summary>Selects <paramref name="commitId"/> in History; returns false (after the toast) when it was not found.</summary>
    public async Task<bool> RevealAsync(string commitId)
    {
        // The commit may not match the filter: list everything again before looking.
        _history.Filter.Reset();
        if (await FindAsync(commitId))
        {
            return true;
        }

        // The branch's whole history is listed and lacks it: it is on another branch.
        if (_history.Filter.Branches.Value == GitGui.Domain.Git.HistoryBranches.All || _history.HasMore)
        {
            _state.Show(OperationOutcome.Rejected("Open in History", $"{Short(commitId)} is not in the first {Limit} commits of {Listed()}."));
            return false;
        }

        _history.Filter.ShowAllBranches();
        if (await FindAsync(commitId))
        {
            return true;
        }

        var complete = !_history.HasMore;
        _history.Filter.Branches = HistoryBranchesOption.Current;
        _state.Show(OperationOutcome.Rejected("Open in History", complete
            ? $"{Short(commitId)} is not on any branch, remote branch or tag."
            : $"{Short(commitId)} is not in the first {Limit} commits of all branches."));
        return false;
    }

    private static string Limit => (MaxPages * HistoryViewModel.PageSize).ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    private static string Short(string commitId) => commitId[..Math.Min(7, commitId.Length)];

    private string Listed() => _history.Filter.Branches.Value == GitGui.Domain.Git.HistoryBranches.All ? "all branches"
        : _sessions.Current?.Status.Branch is { IsDetached: false } current ? current.Head : "HEAD";

    private async Task<bool> FindAsync(string commitId)
    {
        await _history.EnsureLoadedAsync();
        for (var page = 1; ; page++)
        {
            if (_history.Commits.FirstOrDefault(row => row.Summary.Id == commitId) is { } row)
            {
                _history.SelectedCommit = row;
                return true;
            }

            if (!_history.HasMore || page >= MaxPages)
            {
                break;
            }

            await _history.LoadMoreCommand.ExecuteAsync(null);
        }

        return false;
    }
}
