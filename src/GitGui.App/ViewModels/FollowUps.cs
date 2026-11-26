using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Links between features that live in different regions: after a merge, conflicts
/// show Changes with the first conflicted file selected and a squash focuses the summary; the bar's Commit merge focuses the
/// summary; amending a pushed commit, or a rebase that rewrote pushed commits, offers "Force push…" on its toast; a rebase,
/// an edit of the branch's commits, a cherry-pick or a revert that stopped selects the first conflicted file; a reset that
/// rewrote pushed commits offers "Force push…", and History selects the commit a reset moved to; a fetch, pull or push that
/// Git refused because of a lock file offers "Remove lock file…"; Delete on origin… offers Fetch
/// and Remove lock file… the same way.
/// </summary>
public static class FollowUps
{
    public static void Attach(ToolbarViewModel toolbar, WorkspaceViewModel workspace)
    {
        var merge = toolbar.Branches.Actions.Merge;
        workspace.Commit.ForcePushOffer = toolbar.Remote.ForcePush.Offer;
        var rebase = toolbar.Branches.Actions.Rebase;
        rebase.ForcePushOffer = toolbar.Remote.ForcePush.Offer;
        var edit = toolbar.Branches.Actions.EditCommits;
        edit.ForcePushOffer = toolbar.Remote.ForcePush.Offer;
        workspace.History.EditActions = new HistoryEditActions(workspace.History, edit);
        workspace.History.BranchActions = new HistoryBranchActions(workspace.History, toolbar.Branches.Edit.CreateAt);
        var commitActions = workspace.Modes.CommitActions;
        var historyActions = workspace.History.CommitActions = new HistoryCommitActions(workspace.History, commitActions);
        commitActions.Reset.ForcePushOffer = toolbar.Remote.ForcePush.Offer;
        commitActions.Reset.Moved += (_, headId) => historyActions.Reveal(headId);
        var steps = workspace.Changes.Operation.Steps;
        steps.ForcePushOffer = toolbar.Remote.ForcePush.Offer;
        AttachLinks(toolbar, workspace);

        // The operation bar's Commit merge: the composer holds the merge message; put the cursor there.
        workspace.Changes.Operation.CommitRequested += (_, _) =>
        {
            workspace.ShowChangesCommand.Execute(null);
            workspace.Commit.RequestFocus();
        };

        merge.Merged += (_, run) =>
        {
            switch (run.Result?.Outcome)
            {
                case MergeOutcome.Conflicted:
                    workspace.ShowChangesCommand.Execute(null);
                    workspace.Changes.SelectFirst();
                    break;
                case MergeOutcome.Squashed:
                    workspace.ShowChangesCommand.Execute(null);
                    workspace.Commit.RequestFocus();
                    break;
            }
        };

        void SelectConflict(object? sender, Application.Rebase.RebaseRun run)
        {
            if (run.Result is { Outcome: RebaseOutcome.Stopped } or { AutostashConflicted: true })
            {
                workspace.ShowChangesCommand.Execute(null);
                workspace.Changes.SelectFirst();
            }
        }

        rebase.Rebased += SelectConflict;
        toolbar.Branches.Actions.CherryPick.Picked += SelectConflict;
        commitActions.Revert.Reverted += SelectConflict;
        edit.Rewrote += SelectConflict;
        steps.Stepped += SelectConflict;
    }

    private static void AttachLinks(ToolbarViewModel toolbar, WorkspaceViewModel workspace)
    {
        toolbar.Remote.LockFileOffer = toolbar.Remote.LockFile.Offer;
        toolbar.Remote.ForcePush.LockFileOffer = toolbar.Remote.LockFile.Offer;

        // Delete on origin…: Fetch after a refused lease or an unknown cancel, and the lock file.
        var remoteDelete = toolbar.Branches.Edit.RemoteDelete;
        remoteDelete.FetchCommand = toolbar.Remote.FetchCommand;
        remoteDelete.LockFileOffer = toolbar.Remote.LockFile.Offer;

        // Open in History from the File tab: History selects the commit, or the File tab stays.
        workspace.FileHistory.RevealRequested += (_, commitId) =>
        {
            workspace.ShowHistoryCommand.Execute(null);
            workspace.History.Reveal.Start(commitId, () => workspace.File.ShowCommand.Execute(null));
        };

        // F5 and window focus read the open conflicted file again, so edits made in another tool show.
        toolbar.Repository.Refreshed += (_, _) => workspace.Changes.ConflictEditor.Refresh();
    }
}
