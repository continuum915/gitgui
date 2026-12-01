using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using GitGui.Domain.App;

namespace GitGui.App.ViewModels;

/// <summary>
/// The palette's Commands section: each row runs the same command object as its button or shortcut, so enablement,
/// refusals and toasts are unchanged. Only features that exist are listed.
/// </summary>
public static class PaletteCommands
{
    public const string Section = "Commands";

    private const string NoRepository = "Open a repository first";

    public static IEnumerable<PaletteItem> From(ToolbarViewModel toolbar, SidebarViewModel sidebar, WorkspaceViewModel workspace)
    {
        var repository = toolbar.Repository;
        var remote = toolbar.Remote;
        string? NeedsRepository() => repository.HasRepository ? null : NoRepository;

        foreach (var item in Remote(remote))
        {
            yield return item;
        }

        yield return Item("Refresh", repository.RefreshCommand, NeedsRepository, "F5", ["reload", "status"]);
        foreach (var item in WorkingTree(workspace, sidebar, repository, NeedsRepository))
        {
            yield return item;
        }

        yield return Item("Show Changes", workspace.ShowChangesCommand, null, "Ctrl 1", ["working tree", "status"]);
        yield return Item("Show History", workspace.ShowHistoryCommand, null, "Ctrl 2", ["log", "commits"]);
        yield return Item("Show Compare", workspace.ShowCompareCommand, NeedsRepository, "Ctrl 3", ["diff", "worktrees"]);
        yield return Item("Compare with worktree…", workspace.Compare.Sides.PickBCommand, NeedsRepository, aliases: ["diff worktree"]);
        yield return Item("Compare with branch…", workspace.Compare.Sides.PickBCommand, NeedsRepository, aliases: ["diff branch"]);
        yield return Item("Toggle sidebar", sidebar.ToggleCommand, null, "Ctrl B", ["hide", "show"]);
        yield return Item("Unified diff", workspace.Diff.Layout.ShowUnifiedCommand, null, aliases: ["inline"]);
        yield return Item("Split diff", workspace.Diff.Layout.ShowSplitCommand, null, aliases: ["side by side"]);
        foreach (var theme in toolbar.Theme.Choices)
        {
            var label = $"Theme: {theme}";
            yield return Item(label, new RelayCommand(() => toolbar.Theme.Preference = theme), null, aliases: [theme.ToString(), "appearance"]);
        }

        foreach (var item in Repositories(toolbar, NeedsRepository).Concat(Folder(toolbar)).Concat(RepositoryGroups(toolbar)).Concat(EditCommits(toolbar, workspace)).Concat(CommitActions(workspace)).Concat(Conflicts(workspace)))
        {
            yield return item;
        }
    }

    // The open repository's folder on disk.
    private static IEnumerable<PaletteItem> Folder(ToolbarViewModel toolbar)
    {
        yield return Item("Open in Explorer", toolbar.Repository.Folder.OpenInExplorerCommand, () => toolbar.Repository.HasRepository ? null : NoRepository, "Ctrl Shift E",
            ["reveal", "show in explorer", "file manager", "open folder", "browse folder"]);
        yield return Item("Open in Terminal", toolbar.Repository.Folder.OpenInTerminalCommand, () => toolbar.Repository.HasRepository ? null : NoRepository, "Ctrl Shift T",
            ["shell", "console", "command line", "command prompt", "powershell", "cmd", "bash"]);
    }

    // Repository groups: the open repository into a group, or into a new one (an empty group without a repository).
    private static IEnumerable<PaletteItem> RepositoryGroups(ToolbarViewModel toolbar)
    {
        var groups = toolbar.Picker.Lists.Groups.Edit;
        yield return Item("Add to group…", groups.AddOpenCommand, () => toolbar.Repository.HasRepository ? null : "No repository open", aliases: ["repository group", "folder", "organize"]);
        yield return Item("New repository group…", groups.NewGroupCommand, null, aliases: ["repository group", "create group", "folder", "organize"]);
    }

    // Interactive rebase: the editor, and the History selection's quick actions while History shows a commit.
    private static IEnumerable<PaletteItem> EditCommits(ToolbarViewModel toolbar, WorkspaceViewModel workspace)
    {
        var edit = toolbar.Branches.Actions.EditCommits;
        yield return Item("Edit branch commits…", edit.ShowCommand, () => edit.Hint, aliases: ["interactive rebase", "rebase -i", "reorder", "squash", "fixup"]);
        if (!workspace.IsHistory || workspace.History.SelectedCommit is not { } row || workspace.History.EditActions is not { } actions)
        {
            yield break;
        }

        yield return Item($"Reword {row.Hash}…", actions.RewordCommand, () => actions.Reason(row, Domain.Git.RebaseAction.Reword), aliases: ["rename commit", "edit message"])
            with { RecentKey = "Reword a commit…" };
        yield return Item($"Squash {row.Hash} into previous…", actions.SquashCommand, () => actions.Reason(row, Domain.Git.RebaseAction.Squash), aliases: ["squash", "combine", "fixup"])
            with { RecentKey = "Squash a commit…" };
        yield return Item($"Drop {row.Hash}…", actions.DropCommand, () => actions.Reason(row, Domain.Git.RebaseAction.Drop), aliases: ["remove commit", "delete commit"])
            with { RecentKey = "Drop a commit…" };
    }

    // Create a branch at the History selection (branch management), revert and reset: the History
    // selection's while History shows a commit, and resetting the branch to its upstream while that points elsewhere.
    private static IEnumerable<PaletteItem> CommitActions(WorkspaceViewModel workspace)
    {
        var reset = workspace.Modes.CommitActions.Reset;
        if (workspace.IsHistory && workspace.History.SelectedCommit is { } selected && workspace.History.BranchActions is { } branch)
        {
            yield return Item($"Create branch at {selected.Summary.ShortId}…", branch.CreateCommand, () => branch.Reason(selected), aliases: ["new branch", "branch here", "save commit", "branch from commit"])
                with { RecentKey = "Create branch at a commit…" };
        }

        if (workspace.IsHistory && workspace.History.SelectedCommit is { } row && workspace.History.CommitActions is { } actions)
        {
            yield return Item($"Revert {row.Hash}…", actions.RevertCommand, () => actions.RevertReason(row), aliases: ["revert", "undo commit", "back out"])
                with { RecentKey = "Revert a commit…" };
            yield return Item($"Reset {reset.Branch} to {row.Hash}…", actions.ResetCommand, () => actions.ResetReason(row), aliases: ["reset", "move branch", "uncommit", "reset --hard"])
                with { RecentKey = "Reset to a commit…" };
        }

        if (reset.IsUpstreamElsewhere)
        {
            yield return Item(reset.UpstreamLabel, reset.ShowUpstreamCommand, () => reset.UpstreamHint, aliases: ["reset", "reset to remote", "match remote", "reset --hard"])
                with { RecentKey = "Reset to the upstream…" };
        }
    }

    // The conflict editor, while it shows a conflicted file.
    private static IEnumerable<PaletteItem> Conflicts(WorkspaceViewModel workspace)
    {
        if (!workspace.IsChanges || workspace.Changes.ConflictEditor.Current is not { IsEditorShown: true } editor
            || !ReferenceEquals(workspace.MainContent, editor))
        {
            yield break;
        }

        yield return Item("Mark resolved", editor.MarkResolvedCommand, () => editor.CanMarkResolved ? null : "Resolve every conflict first", aliases: ["git add", "conflict"]);
        yield return Item(editor.Panel.UseOursForAllLabel, editor.UseOursForAllCommand, null, aliases: ["ours", "current", "conflict", "for all"]) with { RecentKey = "Use the left side in this file" };
        yield return Item(editor.Panel.UseTheirsForAllLabel, editor.UseTheirsForAllCommand, null, aliases: ["theirs", "incoming", "conflict", "for all"]) with { RecentKey = "Use the right side in this file" };
        yield return Item("Next conflict", workspace.Changes.ConflictEditor.NextCommand, null, "F8", ["merge conflict"]);
        yield return Item("Save file", editor.SaveCommand, null, "Ctrl S", ["conflict"]);
    }

    private static IEnumerable<PaletteItem> Remote(RemoteViewModel remote)
    {
        yield return Item("Fetch", remote.FetchCommand, () => remote.Hint, aliases: ["sync", "download", "update"]);
        yield return Item("Pull", remote.PullCommand, () => remote.PullHint, aliases: ["sync", "update"]);
        yield return Item("Push", remote.PushCommand, () => remote.PushHint, aliases: ["sync", "upload", "publish"]);
        var force = remote.ForcePush;
        yield return Item(force.Label, force.ShowCommand, () => force.Hint, aliases: ["force", "push --force", "overwrite remote"]) with { RecentKey = "Force push…" };
    }

    // Staging, committing, aborting an operation in progress (only while one is) and stashing.
    private static IEnumerable<PaletteItem> WorkingTree(WorkspaceViewModel workspace, SidebarViewModel sidebar, RepositoryBarViewModel repository, Func<string?> needsRepository)
    {
        yield return Item("Stage all", workspace.Changes.StageAllCommand, needsRepository, aliases: ["add"]);
        yield return Item("Unstage all", workspace.Changes.UnstageAllCommand, needsRepository, aliases: ["reset"]);
        yield return Item("Commit…", FocusComposer(workspace, repository), needsRepository, aliases: ["message"]);
        yield return Item("Amend last commit", AmendLast(workspace), () => workspace.Commit.Amend.Unavailable, aliases: ["reword", "commit --amend"]);
        var discard = workspace.Changes.Discard;
        yield return Item("Discard all changes…", discard.DiscardAllCommand, () => discard.AllHint, aliases: ["reset --hard", "throw away"]);
        var operation = workspace.Changes.Operation;
        var all = operation.AllFiles;
        if (all.IsVisible)
        {
            yield return Item(all.UseOursLabel, all.UseOursCommand, () => all.Hint, aliases: ["ours", "resolve all"]) with { RecentKey = "Use the left side in all files…" };
            yield return Item(all.UseTheirsLabel, all.UseTheirsCommand, () => all.Hint, aliases: ["theirs", "resolve all"]) with { RecentKey = "Use the right side in all files…" };
        }

        if (operation.IsOperation)
        {
            yield return Item(operation.AbortLabel, operation.AbortCommand, () => operation.AbortHint, aliases: ["abort", "cancel", "stop"]);
            var steps = operation.Steps;
            if (steps.IsVisible)
            {
                yield return Item(steps.ContinueLabel, steps.ContinueCommand, () => steps.ContinueHint, aliases: ["continue", "go on", "next"]);
                yield return Item("Skip this commit…", steps.SkipCommand, () => steps.SkipHint, aliases: ["skip", "drop commit"]);
            }
        }

        var stashes = sidebar.Lists.Stashes.Actions;
        yield return Item("Stash changes…", stashes.SaveCommand, () => stashes.SaveHint, aliases: ["save", "shelve"]);
    }

    private static IEnumerable<PaletteItem> Repositories(ToolbarViewModel toolbar, Func<string?> needsRepository)
    {
        var create = toolbar.Picker.Create;
        yield return Item("Open repository…", toolbar.Picker.ShowOpenDialogCommand, null, aliases: ["folder", "browse"]);
        yield return Item("Clone repository…", create.ShowCloneDialogCommand, () => create.Hint, aliases: ["url", "github", "copy"]);
        yield return Item("New repository…", create.ShowNewDialogCommand, () => create.Hint, aliases: ["init", "create repository", "empty"]);
        yield return Item("New branch…", toolbar.Branches.OpenCommand, needsRepository, aliases: ["create branch", "checkout"]);
        var rename = toolbar.Branches.Edit.Rename;
        yield return Item(rename.Current is { } current ? $"Rename {current}…" : "Rename the current branch…", rename.ShowCommand, () => rename.Hint, aliases: ["rename branch", "branch -m", "move branch"])
            with { RecentKey = "Rename the current branch…" };
        var upstream = toolbar.Branches.Edit.Upstream;
        yield return Item(upstream.Current is { } tracked ? $"Set upstream of {tracked}…" : "Set upstream of the current branch…", upstream.ShowCommand, () => upstream.Hint,
                aliases: ["upstream", "track", "tracking branch", "set-upstream-to", "unset-upstream", "stop tracking"])
            with { RecentKey = "Set upstream of the current branch…" };
        var merge = toolbar.Branches.Actions.Merge;
        yield return Item($"Merge a branch into {merge.Current}…", merge.ShowCommand, () => merge.Hint, aliases: ["merge", "combine", "integrate"])
            with { RecentKey = "Merge a branch…" };
        var rebase = toolbar.Branches.Actions.Rebase;
        yield return Item($"Rebase {rebase.Current} onto a branch…", rebase.ShowCommand, () => rebase.Hint, aliases: ["rebase", "replay", "onto", "update branch"])
            with { RecentKey = "Rebase onto a branch…" };
        var pick = toolbar.Branches.Actions.CherryPick;
        yield return Item("Cherry-pick from a branch…", pick.ShowCommand, () => pick.Hint, aliases: ["cherry-pick", "pick", "backport", "copy commits"]);
        var add = toolbar.Picker.Worktrees.Actions.Add;
        yield return Item("Add worktree…", add.ShowCommand, () => add.Hint, aliases: ["worktree", "new worktree", "check out in a new folder"]);
        if (toolbar.Repository.IsGitMissing)
        {
            yield return Item("Check Git again", toolbar.Repository.CheckGitAgainCommand, null);
        }
    }

    internal static ICommand FocusComposer(WorkspaceViewModel workspace, RepositoryBarViewModel repository) => new RelayCommand(
        () =>
        {
            workspace.ShowChangesCommand.Execute(null);
            workspace.Commit.RequestFocus();
        },
        () => repository.HasRepository);

    // Ticks Amend (which loads the last commit's message) and puts the cursor in the summary.
    internal static ICommand AmendLast(WorkspaceViewModel workspace) => new RelayCommand(
        () =>
        {
            workspace.ShowChangesCommand.Execute(null);
            workspace.Commit.Amend.IsAmending = true;
            workspace.Commit.RequestFocus();
        },
        () => workspace.Commit.Amend.CanAmend);

    private static PaletteItem Item(string label, ICommand command, Func<string?>? reason, string? shortcut = null, IReadOnlyList<string>? aliases = null) =>
        new(Section, label, command) { Reason = reason, Shortcut = shortcut, Aliases = aliases ?? [], RecentKey = label };
}
