namespace GitGui.App.ViewModels;

/// <summary>The palette's commands for the working tree (see <see cref="PaletteCommands"/>).</summary>
public static class PaletteWorkingTree
{
    // Staging, committing, aborting an operation in progress (only while one is) and stashing.
    public static IEnumerable<PaletteItem> Items(WorkspaceViewModel workspace, SidebarViewModel sidebar, RepositoryBarViewModel repository, Func<string?> needsRepository)
    {
        yield return PaletteCommands.Item("Stage all", workspace.Changes.StageAllCommand, needsRepository, aliases: ["add"]);
        yield return PaletteCommands.Item("Unstage all", workspace.Changes.UnstageAllCommand, needsRepository, aliases: ["reset"]);
        yield return PaletteCommands.Item("Commit…", PaletteCommands.FocusComposer(workspace, repository), needsRepository, aliases: ["message"]);
        yield return PaletteCommands.Item("Amend last commit", PaletteCommands.AmendLast(workspace), () => workspace.Commit.Amend.Unavailable, aliases: ["reword", "commit --amend"]);
        var ignore = workspace.Changes.Ignore;
        yield return PaletteCommands.Item("Ignore selected files…", ignore.RequestCommand, () => ignore.Hint, aliases: [".gitignore", "exclude", "untracked"]);
        var discard = workspace.Changes.Discard;
        yield return PaletteCommands.Item("Discard all changes…", discard.DiscardAllCommand, () => discard.AllHint, aliases: ["reset --hard", "throw away"]);
        var operation = workspace.Changes.Operation;
        var all = operation.AllFiles;
        if (all.IsVisible)
        {
            yield return PaletteCommands.Item(all.UseOursLabel, all.UseOursCommand, () => all.Hint, aliases: ["ours", "resolve all"]) with { RecentKey = "Use the left side in all files…" };
            yield return PaletteCommands.Item(all.UseTheirsLabel, all.UseTheirsCommand, () => all.Hint, aliases: ["theirs", "resolve all"]) with { RecentKey = "Use the right side in all files…" };
        }

        if (operation.IsOperation)
        {
            yield return PaletteCommands.Item(operation.AbortLabel, operation.AbortCommand, () => operation.AbortHint, aliases: ["abort", "cancel", "stop"]);
            var steps = operation.Steps;
            if (steps.IsVisible)
            {
                yield return PaletteCommands.Item(steps.ContinueLabel, steps.ContinueCommand, () => steps.ContinueHint, aliases: ["continue", "go on", "next"]);
                yield return PaletteCommands.Item("Skip this commit…", steps.SkipCommand, () => steps.SkipHint, aliases: ["skip", "drop commit"]);
            }
        }

        var stashes = sidebar.Lists.Stashes.Actions;
        yield return PaletteCommands.Item("Stash changes…", stashes.SaveCommand, () => stashes.SaveHint, aliases: ["save", "shelve"]);
    }
}
