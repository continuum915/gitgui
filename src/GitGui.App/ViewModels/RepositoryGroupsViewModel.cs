using System.Globalization;
using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;

namespace GitGui.App.ViewModels;

/// <summary>
/// A grouped repository in the repository menu: folder name and dim path like a recent row. The open clone shows the check mark in
/// place (groups never reshuffle when you switch); a missing folder stays, faint with a "missing" pill.
/// </summary>
public sealed record RepositoryGroupMemberRow(string Path, string Group, bool IsOpen, bool IsMissing)
{
    /// <summary>The row's context menu: Move to group and Remove from group.</summary>
    public IReadOnlyList<RepositoryGroupMenuItem> Menu { get; init; } = [];

    public string Name => RepositoryGroupText.FolderName(Path);

    public bool ShowsFolderIcon => !IsOpen;

    public string Tooltip => IsMissing ? $"{Path} was not found. Click to remove it from {Group}." : Path;
}

/// <summary>A group's section in the repository menu: a header with chevron, name and member count, then its members unless collapsed.</summary>
public sealed record RepositoryGroupSection(string Name, IReadOnlyList<RepositoryGroupMemberRow> Members, bool Collapsed)
{
    public bool IsExpanded => !Collapsed;

    public string Count => Members.Count.ToString(CultureInfo.InvariantCulture);

    public string ToggleTip => Collapsed ? $"Show the repositories in {Name}" : $"Hide the repositories in {Name}";
}

/// <summary>
/// The repository groups in the repository menu: one section per group, sorted by name,
/// each folded or not as saved. Clicking a member opens it as a recent row does; a missing one offers Remove from group instead.
/// </summary>
public sealed class RepositoryGroupsViewModel : ViewModelBase
{
    public const string RemoveResult = "remove";

    private readonly IRepositoryGroupsWorkflow _workflow;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private Func<string, bool> _isOpen = _ => false;
    private IReadOnlyList<RepositoryGroupSection> _sections = Array.Empty<RepositoryGroupSection>();

    public RepositoryGroupsViewModel(IRepositoryGroupsWorkflow workflow, RepositoryBarViewModel repository, OperationStateViewModel state, OverlayViewModel overlay, WorktreeListViewModel worktrees)
    {
        _workflow = workflow;
        Repository = repository;
        _state = state;
        _overlay = overlay;
        OpenCommand = new AsyncActionCommand(row => OpenAsync(row as RepositoryGroupMemberRow), state.Report);
        ToggleCommand = new AsyncActionCommand(section => ToggleAsync(section as RepositoryGroupSection), state.Report);
        Edit = new RepositoryGroupEditViewModel(this, workflow, worktrees, overlay, state);
    }

    /// <summary>A member was chosen or a group dialog shows: the menu closes first.</summary>
    public event EventHandler? Opening;

    /// <summary>The saved groups changed (not raised by <see cref="Show"/>), so lists that leave grouped clones out update.</summary>
    public event EventHandler? Changed;

    public RepositoryBarViewModel Repository { get; }

    /// <summary>Add, move, remove, new group, rename and delete.</summary>
    public RepositoryGroupEditViewModel Edit { get; }

    public IReadOnlyList<RepositoryGroupSection> Sections
    {
        get => _sections;
        private set
        {
            if (SetField(ref _sections, value))
            {
                Raise(nameof(HasGroups));
            }
        }
    }

    public bool HasGroups => _sections.Count > 0;

    /// <summary>Every grouped path (clones), for the recent list to leave out.</summary>
    public IEnumerable<string> GroupedPaths => _workflow.Groups.SelectMany(group => group.Paths);

    public IReadOnlyList<string> GroupNames => _workflow.Groups.Select(group => group.Name).ToArray();

    /// <summary>Parameter: a <see cref="RepositoryGroupMemberRow"/>.</summary>
    public AsyncActionCommand OpenCommand { get; }

    /// <summary>Parameter: a <see cref="RepositoryGroupSection"/>. Folds or unfolds it and saves that.</summary>
    public AsyncActionCommand ToggleCommand { get; }

    /// <summary>Rebuilds the sections; <paramref name="isOpen"/> says whether a member is the open clone.</summary>
    public void Show(Func<string, bool> isOpen)
    {
        _isOpen = isOpen;
        Rebuild();
    }

    /// <summary>Closes the repository menu (before a dialog).</summary>
    public void CloseMenu() => Opening?.Invoke(this, EventArgs.Empty);

    /// <summary>Runs a workflow change, shows its warning or <paramref name="done"/>, and rebuilds the sections.</summary>
    public async Task<RepositoryGroupResult> ApplyAsync(Task<RepositoryGroupResult> change, string? done = null)
    {
        var result = await change;
        if (result.Warning is not null)
        {
            _state.Show(OperationOutcome.Rejected("Repository groups", result.Warning));
        }
        else if (done is not null)
        {
            _state.Show(OperationOutcome.Succeeded("Repository groups", done));
        }

        Rebuild();
        Changed?.Invoke(this, EventArgs.Empty);
        return result;
    }

    private void Rebuild() =>
        Sections = _workflow.Groups
            .Select(group => new RepositoryGroupSection(group.Name, group.Paths.Select(path => Member(path, group.Name)).ToArray(), group.Collapsed))
            .ToArray();

    private RepositoryGroupMemberRow Member(string path, string group)
    {
        var isOpen = _isOpen(path);
        return new RepositoryGroupMemberRow(path, group, isOpen, !isOpen && _workflow.IsMissing(path)) { Menu = Edit.MenuFor(path, group) };
    }

    private async Task OpenAsync(RepositoryGroupMemberRow? row)
    {
        if (row is null)
        {
            return;
        }

        CloseMenu();
        if (row.IsMissing)
        {
            await ShowMissingAsync(row);
            return;
        }

        await Repository.OpenRecentCommand.ExecuteAsync(row.Path);
    }

    private async Task ShowMissingAsync(RepositoryGroupMemberRow row)
    {
        var dialog = new DialogViewModel($"{row.Path} was not found.")
        {
            Subtitle = $"It may have been moved or deleted. Removing it from {row.Group} changes nothing on disk."
        };
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Remove from group", RemoveResult, DialogButtonKind.Primary);
        if (await _overlay.ShowAsync(dialog) == RemoveResult)
        {
            await ApplyAsync(_workflow.RemoveAsync(row.Path), $"Removed {row.Name} from {row.Group}.");
        }
    }

    private async Task ToggleAsync(RepositoryGroupSection? section)
    {
        if (section is not null)
        {
            await ApplyAsync(_workflow.SetCollapsedAsync(section.Name, !section.Collapsed));
        }
    }

    protected override void OnDisposed() => Edit.Dispose();
}
