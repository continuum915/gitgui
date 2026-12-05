using CommunityToolkit.Mvvm.Input;

namespace GitGui.App.ViewModels;

/// <summary>
/// The palette's sections, in order: Recent (empty filter only), Commands, Branches, Changed files, Files (with a filter only), Stashes, Worktrees, Recent repositories, Repository groups. Each row acts through the
/// view model that owns the data (the branch picker, the Changes lists, the stash list, the repository picker), so the palette adds
/// no behaviour of its own.
/// </summary>
public static class PaletteSources
{
    /// <summary>With an empty filter, the branch, file and recents sections show at most this many rows.</summary>
    public const int EmptyFilterLimit = 5;

    /// <summary>With an empty filter, the Commands section shows at most this many rows, so the sections after it are in view.</summary>
    public const int CommandsEmptyFilterLimit = 8;

    public static void Attach(CommandPaletteViewModel palette, ToolbarViewModel toolbar, SidebarViewModel sidebar, WorkspaceViewModel workspace, IdentityChipViewModel identity, HelpViewModel help, SettingsViewModel settings)
    {
        IEnumerable<PaletteItem> Commands() => PaletteCommands.From(toolbar, sidebar, workspace).Concat(PaletteFiles.Commands(workspace)).Append(Identity(identity)).Append(SwitchIdentity(identity)).Append(Settings(settings)).Append(Identities(identity.Identities)).Concat(Tags(sidebar, workspace)).Concat(Help(help));
        palette.AddSource(new PaletteSource(() => Recent(palette.Recents, Commands())) { OnlyWhenEmpty = true });
        palette.AddSource(new PaletteSource(Commands) { EmptyFilterLimit = CommandsEmptyFilterLimit });
        palette.AddSource(new PaletteSource(() => Branches(toolbar))
        {
            Load = toolbar.Branches.EnsureLoadedAsync,
            EmptyFilterLimit = EmptyFilterLimit
        });
        palette.AddSource(new PaletteSource(() => Files(workspace)) { EmptyFilterLimit = EmptyFilterLimit });
        PaletteFiles.Attach(palette, workspace);
        var stashes = sidebar.Lists.Stashes;
        palette.AddSource(new PaletteSource(() => Stashes(stashes))
        {
            Load = () => stashes.EnsureLoadedAsync(evenWhenHidden: true),
            EmptyFilterLimit = EmptyFilterLimit
        });
        palette.AddSource(new PaletteSource(() => Worktrees(sidebar.Lists.Worktrees, workspace.Compare.Sides)) { EmptyFilterLimit = EmptyFilterLimit });
        palette.AddSource(new PaletteSource(() => Recents(toolbar.Picker.Lists)) { EmptyFilterLimit = EmptyFilterLimit });
        palette.AddSource(new PaletteSource(() => Groups(toolbar.Picker.Lists.Groups)) { EmptyFilterLimit = EmptyFilterLimit });
    }

    /// <summary>"Repository identity…": opens the Identity panel, as the status bar chip does.</summary>
    public static PaletteItem Identity(IdentityChipViewModel identity) =>
        new(PaletteCommands.Section, "Repository identity…", identity.OpenCommand)
        {
            Reason = () => identity.HasRepository ? null : "Open a repository first",
            Aliases = ["credentials", "account", "author", "ssh key", "login", "who am i"],
            RecentKey = "Repository identity…",
        };

    /// <summary>"Switch identity…": the switch dialog, dimmed without a repository.</summary>
    public static PaletteItem SwitchIdentity(IdentityChipViewModel identity) =>
        new(PaletteCommands.Section, "Switch identity…", identity.Switch.OpenCommand)
        {
            Reason = () => identity.HasRepository ? null : "Open a repository first",
            Aliases = ["change account", "use another account", "author", "ssh key"],
            RecentKey = "Switch identity…",
        };

    /// <summary>"Create tag at HEAD…", and "Create tag at a1b2c3d4…" for History's selected commit.</summary>
    public static IEnumerable<PaletteItem> Tags(SidebarViewModel sidebar, WorkspaceViewModel workspace)
    {
        var create = sidebar.Lists.Tags.Create;
        string[] aliases = ["tag", "new tag", "release", "version"];
        yield return new(PaletteCommands.Section, "Create tag at HEAD…", create.ShowCommand)
        {
            Reason = () => create.Hint ?? (create.ShowCommand.CanExecute(null) ? null : "There is no commit to tag yet"),
            Aliases = aliases,
            RecentKey = "Create tag at HEAD…",
        };
        if (workspace.IsHistory && workspace.History.SelectedCommit is { } row && workspace.History.TagActions is { } actions)
        {
            yield return new(PaletteCommands.Section, $"Create tag at {row.Summary.ShortId}…", actions.CreateCommand)
            {
                Reason = () => actions.Reason(row),
                Aliases = aliases,
                RecentKey = "Create tag at a commit…",
            };
        }
    }

    /// <summary>"Settings…": the app's options (Ctrl+,).</summary>
    public static PaletteItem Settings(SettingsViewModel settings) =>
        new(PaletteCommands.Section, "Settings…", settings.OpenCommand)
        {
            Shortcut = "Ctrl+,",
            Aliases = ["preferences", "options", "theme", "diff layout"],
            RecentKey = "Settings…",
        };

    /// <summary>"Identities…": Settings' saved identities page.</summary>
    public static PaletteItem Identities(IdentitiesViewModel identities) =>
        new(PaletteCommands.Section, "Identities…", identities.OpenCommand)
        {
            Aliases = ["saved identities", "accounts", "ssh keys", "settings"],
            RecentKey = "Identities…",
        };

    /// <summary>Help: the Keyboard shortcuts and About dialogs.</summary>
    public static IEnumerable<PaletteItem> Help(HelpViewModel help)
    {
        yield return new(PaletteCommands.Section, "Keyboard shortcuts", help.ShowShortcutsCommand)
        {
            Shortcut = "F1",
            Aliases = ["keys", "hotkeys", "keybindings", "help"],
            RecentKey = "Keyboard shortcuts",
        };
        yield return new(PaletteCommands.Section, $"About {HelpViewModel.AppName}", help.ShowAboutCommand)
        {
            Aliases = ["version", "help", "info"],
            RecentKey = "About",
        };
    }

    /// <summary>The commands last run from the palette, newest first, as they are now (an unavailable one is dimmed).</summary>
    public static IEnumerable<PaletteItem> Recent(PaletteRecentsViewModel recents, IEnumerable<PaletteItem> commands)
    {
        var byKey = commands.Where(item => item.RecentKey is not null).GroupBy(item => item.RecentKey!).ToDictionary(group => group.Key, group => group.First());
        return recents.Keys.Where(byKey.ContainsKey).Select(key => byKey[key] with { Section = "Recent" });
    }

    /// <summary>
    /// Local branches, current first, then remote branches no local branch tracks. Choosing one does what the branch picker does: switch, open the
    /// worktree holding it, or check the remote branch out as a local tracking branch.
    /// </summary>
    public static IEnumerable<PaletteItem> Branches(ToolbarViewModel toolbar)
    {
        if (!toolbar.Repository.HasRepository)
        {
            yield break;
        }

        var root = toolbar.Repository.ActiveRoot;
        foreach (var row in toolbar.Branches.Local.OrderByDescending(row => row.IsCurrent))
        {
            var picked = new PickerBranchRow(row, root);
            yield return new PaletteItem("Branches", row.Name, toolbar.BranchFilter.ActivateCommand)
            {
                Parameter = picked,
                Marker = row.IsCurrent ? "✓" : null,
                Detail = picked.WorktreeName is { } worktree ? $"open {worktree}" : row.IsCurrent ? "current" : null,
                Aliases = ["switch", "checkout"]
            };
        }

        // Remote branches after the local ones; those a local branch already tracks are left out.
        foreach (var row in toolbar.Branches.Remote.Where(row => row.Target is { TrackedBy: null }))
        {
            var target = row.Target!;
            yield return new PaletteItem("Branches", row.Name, toolbar.BranchFilter.ActivateCommand)
            {
                Parameter = new PickerBranchRow(row, root),
                Detail = target.Taken is null ? $"remote · creates {target.LocalName}" : $"remote · {target.LocalName} exists, choose a name",
                Aliases = ["checkout", "remote"]
            };
        }
    }

    /// <summary>Conflicted, staged and unstaged files; choosing one shows it in Changes with its diff.</summary>
    public static IEnumerable<PaletteItem> Files(WorkspaceViewModel workspace)
    {
        var changes = workspace.Changes;
        var select = new RelayCommand<ChangeEntryViewModel>(entry =>
        {
            workspace.ShowChangesCommand.Execute(null);
            if (entry?.Section == ChangeSection.Staged)
            {
                changes.SelectedStaged = entry;
            }
            else
            {
                changes.SelectedWorking = entry;
            }
        });

        foreach (var entry in changes.Conflicts.Concat(changes.Staged).Concat(changes.Working))
        {
            yield return new PaletteItem("Changed files", entry.Path, select)
            {
                Parameter = entry,
                Marker = entry.Badge,
                Detail = entry.Section switch { ChangeSection.Staged => "staged", ChangeSection.Conflict => "conflict", _ => "unstaged" },
                IsPath = true
            };
        }
    }

    /// <summary>The stashes, newest first; choosing one restores it and removes it, like the row's Apply.</summary>
    public static IEnumerable<PaletteItem> Stashes(StashesViewModel stashes) =>
        stashes.Rows.Select(row => new PaletteItem("Stashes", $"Apply stash: {row.Message}", stashes.Actions.PopCommand)
        {
            Parameter = row.Stash,
            Detail = row.HasBranch ? $"{row.Branch} · {row.Age}" : row.Age,
            Reason = () => stashes.Actions.ChangeHint,
            Aliases = ["restore", "pop", "unstash"]
        });

    /// <summary>
    /// The clone's worktrees: "Open worktree: <name>" and "Compare with worktree <name>" for each other one, "Remove worktree: <name>", and
    /// clean up when some are missing.
    /// </summary>
    public static IEnumerable<PaletteItem> Worktrees(WorktreeListViewModel worktrees, CompareSidesViewModel compare)
    {
        var actions = worktrees.Actions;
        foreach (var row in worktrees.Rows.Where(row => !row.IsOpen && !row.IsMissing))
        {
            yield return new PaletteItem("Worktrees", $"Open worktree: {row.Name}", worktrees.OpenCommand)
            {
                Parameter = row,
                Detail = row.BranchText,
                Aliases = ["switch worktree", row.Path]
            };
        }

        foreach (var row in worktrees.Rows.Where(row => !row.IsOpen && row.CanCompare))
        {
            yield return new PaletteItem("Worktrees", $"Compare with worktree {row.Name}", compare.CompareWithWorktreeCommand)
            {
                Parameter = row.Path,
                Detail = row.BranchText,
                Aliases = ["diff worktree", row.Path]
            };
        }

        foreach (var row in worktrees.Rows.Where(row => row.CanRemove))
        {
            yield return new PaletteItem("Worktrees", $"Remove worktree: {row.Name}", actions.RemoveCommand)
            {
                Parameter = row,
                Detail = row.Path,
                Aliases = ["delete worktree", row.BranchText]
            };
        }

        if (worktrees.HasMissing)
        {
            yield return new PaletteItem("Worktrees", "Clean up missing worktrees", worktrees.CleanUpCommand) { Detail = worktrees.CleanUpLabel, Aliases = ["prune"] };
        }
    }

    /// <summary>
    /// Recently opened repositories as the repository menu lists them: folded by clone, without the open clone and without grouped
    /// clones. Choosing one opens it.
    /// </summary>
    public static IEnumerable<PaletteItem> Recents(RepositoryMenuListsViewModel lists) =>
        lists.Recents.Select(row => new PaletteItem("Recent repositories", row.Name, lists.Repository.OpenRecentCommand)
        {
            Parameter = row.Path,
            Detail = row.Path,
            Aliases = [row.Path]
        });

    /// <summary>
    /// Every grouped repository: label the folder name, detail "group · path", and the group name and path as aliases, so typing a
    /// group's name lists its members. A missing folder is dimmed.
    /// </summary>
    public static IEnumerable<PaletteItem> Groups(RepositoryGroupsViewModel groups)
    {
        var open = new RelayCommand<RepositoryGroupMemberRow>(row => groups.OpenCommand.Execute(row), row => row is { IsMissing: false });
        return groups.Sections.SelectMany(section => section.Members).Select(row => new PaletteItem("Repository groups", row.Name, open)
        {
            Parameter = row,
            Marker = row.IsOpen ? "✓" : null,
            Detail = $"{row.Group} · {row.Path}",
            Reason = () => "Folder not found",
            Aliases = [row.Group, row.Path]
        });
    }
}
