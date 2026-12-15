using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;

namespace GitGui.App.ViewModels;

/// <summary>
/// The menu bar in the title bar: File, Edit, View, Repository and Help. Every row runs the same command object as its
/// toolbar button, palette row or shortcut, so enablement, refusals and toasts are unchanged; rows are ignored while a
/// dialog is open. Labels and states are read again each time a menu opens (<see cref="MenuEntry.Refresh"/>).
/// </summary>
public sealed class MainMenuViewModel
{
    private const string NoRepository = "Open a repository first";

    private readonly ToolbarViewModel _toolbar;
    private readonly OverlayViewModel _overlay;
    private readonly GatedCommand _openRecent;
    private readonly Dictionary<TextEdit, ICommand> _edits;

    public MainMenuViewModel(ToolbarViewModel toolbar, SidebarViewModel sidebar, WorkspaceViewModel workspace, OverlayViewModel overlay, HelpViewModel help)
    {
        _toolbar = toolbar;
        _overlay = overlay;
        _openRecent = new GatedCommand(toolbar.Repository.OpenRecentCommand, () => overlay.IsOpen);
        _edits = Enum.GetValues<TextEdit>().ToDictionary(edit => edit, edit => (ICommand)new RelayCommand(
            () => TextEditor?.Run(edit),
            () => TextEditor?.CanRun(edit) == true));
        ExitCommand = new RelayCommand(() => ExitRequested?.Invoke(this, EventArgs.Empty));

        Menus =
        [
            File(toolbar),
            Edit(toolbar),
            View(toolbar, sidebar, workspace),
            Repository(toolbar, sidebar, workspace),
            MenuEntry.Submenu("_Help",
                Run("_Keyboard shortcuts…", help.ShowShortcutsCommand, "F1"),
                MenuEntry.Separator(),
                Run($"_About {HelpViewModel.AppName}", help.ShowAboutCommand))
        ];
    }

    /// <summary>File asked the window to close.</summary>
    public event EventHandler? ExitRequested;

    /// <summary>The top-level menus, left to right.</summary>
    public IReadOnlyList<MenuEntry> Menus { get; }

    /// <summary>The text box the Edit menu acts on; set by the window, which tracks focus.</summary>
    public ITextEditor? TextEditor { get; set; }

    public IRelayCommand ExitCommand { get; }

    /// <summary>The entry at <paramref name="path"/> of names ("Repository", "Branch", "Merge…"), or null.</summary>
    public MenuEntry? Find(params string[] path) =>
        path.Length == 0 ? null : Menus.FirstOrDefault(menu => menu.Name == path[0])?.Find(path[1..]);

    private MenuEntry File(ToolbarViewModel toolbar)
    {
        var picker = toolbar.Picker;
        var create = picker.Create;
        var folder = toolbar.Repository.Folder;
        return MenuEntry.Submenu("_File",
            Run("_Open repository…", picker.ShowOpenDialogCommand),
            Run("_Clone repository…", create.ShowCloneDialogCommand, reason: () => create.Hint),
            Run("_New repository…", create.ShowNewDialogCommand, reason: () => create.Hint),
            MenuEntry.Submenu("Open _recent", RecentRepositories, () => RecentRepositories().Any()),
            MenuEntry.Separator(),
            Run("Open in _Explorer", folder.OpenInExplorerCommand, "Ctrl+Shift+E", NeedsRepository),
            Run("Open in _Terminal", folder.OpenInTerminalCommand, "Ctrl+Shift+T", NeedsRepository),
            MenuEntry.Separator(),
            Run("_Settings…", new RelayCommand(() => toolbar.Settings?.OpenCommand.Execute(null)), "Ctrl+,"),
            Run("_Identities…", new RelayCommand(() => toolbar.Identities?.OpenCommand.Execute(null))),
            MenuEntry.Separator(),
            Run("E_xit", ExitCommand, "Alt+F4"));
    }

    // Recent repositories other than the open one, newest first.
    private IEnumerable<MenuEntry> RecentRepositories()
    {
        var repository = _toolbar.Repository;
        return repository.Recents
            .Where(path => !string.Equals(path, repository.ActiveRoot, StringComparison.OrdinalIgnoreCase))
            .Take(10)
            .Select(path => MenuEntry.Shared(path.Replace("_", "__", StringComparison.Ordinal), _openRecent, path));
    }

    private MenuEntry Edit(ToolbarViewModel toolbar) => MenuEntry.Submenu("_Edit",
        Run("_Undo", _edits[TextEdit.Undo], "Ctrl+Z"),
        Run("_Redo", _edits[TextEdit.Redo], "Ctrl+Y"),
        MenuEntry.Separator(),
        Run("Cu_t", _edits[TextEdit.Cut], "Ctrl+X"),
        Run("_Copy", _edits[TextEdit.Copy], "Ctrl+C"),
        Run("_Paste", _edits[TextEdit.Paste], "Ctrl+V"),
        Run("Select _all", _edits[TextEdit.SelectAll], "Ctrl+A"),
        MenuEntry.Separator(),
        Run("Command _palette…", toolbar.Palette.OpenCommand, "Ctrl+K"));

    private MenuEntry View(ToolbarViewModel toolbar, SidebarViewModel sidebar, WorkspaceViewModel workspace)
    {
        var layout = workspace.Diff.Layout;
        var theme = toolbar.Theme;
        var blame = new RelayCommand(() => workspace.Modes.Blame.Options.ToggleCommand.Execute(null), () => workspace.IsFile);
        return MenuEntry.Submenu("_View",
            Run("_Changes", workspace.ShowChangesCommand, "Ctrl+1", isChecked: () => workspace.IsChanges),
            Run("_History", workspace.ShowHistoryCommand, "Ctrl+2", isChecked: () => workspace.IsHistory),
            Run("C_ompare", workspace.ShowCompareCommand, "Ctrl+3", NeedsRepository, isChecked: () => workspace.IsCompare),
            Run("_File history", workspace.File.ShowCommand, "Ctrl+4", () => "Open a file's history first", isChecked: () => workspace.IsFile),
            MenuEntry.Separator(),
            Run("_Repository list", sidebar.Repositories.Mode.ToggleCommand, "Ctrl+Shift+B", isChecked: () => sidebar.Repositories.Mode.IsShown),
            Run("_Sidebar", sidebar.ToggleCommand, "Ctrl+B", isChecked: () => sidebar.IsVisible),
            Run("_Unified diff", layout.ShowUnifiedCommand, isChecked: () => layout.IsUnified),
            Run("S_plit diff", layout.ShowSplitCommand, isChecked: () => layout.IsSplit),
            Run("_Diff or blame", blame, "Alt+B", () => "Open a file's history first"),
            MenuEntry.Separator(),
            MenuEntry.Submenu("_Theme", theme.Choices
                .Select(choice => Run(choice.ToString(), new RelayCommand(() => theme.Preference = choice), isChecked: () => theme.Preference == choice))
                .ToArray()));
    }

    private MenuEntry Repository(ToolbarViewModel toolbar, SidebarViewModel sidebar, WorkspaceViewModel workspace)
    {
        var repository = toolbar.Repository;
        var remote = toolbar.Remote;
        var force = remote.ForcePush;
        var amend = workspace.Commit.Amend;
        var stashes = sidebar.Lists.Stashes.Actions;
        var add = toolbar.Picker.Worktrees.Actions.Add;
        var groups = toolbar.Picker.Lists.Groups.Edit;
        return MenuEntry.Submenu("_Repository", [
            Run("_Refresh", repository.RefreshCommand, "F5", NeedsRepository),
            MenuEntry.Separator(),
            Run("_Fetch", remote.FetchCommand, reason: () => remote.Hint),
            Run("_Pull", remote.PullCommand, reason: () => remote.PullHint),
            Run("P_ush", remote.PushCommand, reason: () => remote.PushHint),
            Run(() => force.Label, force.ShowCommand, reason: () => force.Hint),
            MenuEntry.Separator(),
            Run("_Commit…", PaletteCommands.FocusComposer(workspace, repository), reason: NeedsRepository),
            Run("_Amend last commit", PaletteCommands.AmendLast(workspace), reason: () => amend.Unavailable),
            Run("Stage a_ll", workspace.Changes.StageAllCommand, reason: NeedsRepository),
            Run("U_nstage all", workspace.Changes.UnstageAllCommand, reason: NeedsRepository),
            Run("_Stash changes…", stashes.SaveCommand, reason: () => stashes.SaveHint),
            Run("_Discard all changes…", workspace.Changes.Discard.DiscardAllCommand, reason: () => workspace.Changes.Discard.AllHint),
            MenuEntry.Separator(),
            Branch(toolbar),
            MenuEntry.Submenu("_Tags",
                Run("_Create tag at HEAD…", sidebar.Lists.Tags.Create.ShowCommand, reason: () => sidebar.Lists.Tags.Create.Hint ?? (sidebar.Lists.Tags.Create.ShowCommand.CanExecute(null) ? null : "There is no commit to tag yet"))),
            Run("Add _worktree…", add.ShowCommand, reason: () => add.Hint),
            MenuEntry.Submenu("_Groups",
                Run("_Add to group…", groups.AddOpenCommand, reason: NeedsRepository),
                Run("_New repository group…", groups.NewGroupCommand)),
            .. Operation(workspace.Changes.Operation)]);
    }

    // While an operation is paused or files are conflicted: finishing, aborting, and one side for every file.
    private MenuEntry[] Operation(OperationBarViewModel operation)
    {
        var steps = operation.Steps;
        var all = operation.AllFiles;
        return
        [
            MenuEntry.Separator(() => operation.IsOperation || all.IsVisible),
            Run("Co_mmit merge", operation.CommitMergeCommand, reason: () => operation.CommitMergeTooltip, visible: () => operation.IsMerge),
            Run(() => steps.ContinueLabel, steps.ContinueCommand, reason: () => steps.ContinueHint, visible: () => steps.IsVisible),
            Run("Skip this commit…", steps.SkipCommand, reason: () => steps.SkipHint, visible: () => steps.IsVisible),
            Run(() => operation.AbortLabel, operation.AbortCommand, reason: () => operation.AbortHint, visible: () => operation.IsOperation),
            Run(() => all.UseOursLabel, all.UseOursCommand, reason: () => all.Hint, visible: () => all.IsVisible),
            Run(() => all.UseTheirsLabel, all.UseTheirsCommand, reason: () => all.Hint, visible: () => all.IsVisible)
        ];
    }

    // Branch work on the current branch; "Edit branch commits…" is the interactive rebase editor.
    private MenuEntry Branch(ToolbarViewModel toolbar)
    {
        var branches = toolbar.Branches;
        var rename = branches.Edit.Rename;
        var upstream = branches.Edit.Upstream;
        var actions = branches.Actions;
        return MenuEntry.Submenu("Bra_nch",
            Run("_New branch…", branches.OpenCommand, reason: NeedsRepository),
            Run(() => rename.Current is { } current ? $"Rename {Escape(current)}…" : "Rename the current branch…", rename.ShowCommand, reason: () => rename.Hint),
            Run(() => upstream.Current is { } tracked ? $"Set upstream of {Escape(tracked)}…" : "Set upstream…", upstream.ShowCommand, reason: () => upstream.Hint),
            MenuEntry.Separator(),
            Run(() => $"Merge into {Escape(actions.Merge.Current)}…", actions.Merge.ShowCommand, reason: () => actions.Merge.Hint),
            Run(() => $"Rebase {Escape(actions.Rebase.Current)} onto…", actions.Rebase.ShowCommand, reason: () => actions.Rebase.Hint),
            Run("Cherry-pick from a branch…", actions.CherryPick.ShowCommand, reason: () => actions.CherryPick.Hint),
            Run("Edit branch commits…", actions.EditCommits.ShowCommand, reason: () => actions.EditCommits.Hint));
    }

    private string? NeedsRepository() => _toolbar.Repository.HasRepository ? null : NoRepository;

    // A branch name's underscores are text, not access keys.
    private static string Escape(string? text) => (text ?? string.Empty).Replace("_", "__", StringComparison.Ordinal);

    private MenuEntry Run(string header, ICommand command, string? gesture = null, Func<string?>? reason = null, Func<bool>? visible = null, Func<bool>? isChecked = null) =>
        MenuEntry.Run(header, command, _overlay, gesture, reason, visible, isChecked);

    private MenuEntry Run(Func<string> header, ICommand command, string? gesture = null, Func<string?>? reason = null, Func<bool>? visible = null) =>
        MenuEntry.Run(header, command, _overlay, gesture, reason, visible);
}
