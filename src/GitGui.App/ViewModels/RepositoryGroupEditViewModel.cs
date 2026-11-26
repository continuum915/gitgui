using System.ComponentModel;
using System.Windows.Input;
using GitGui.App.Commands;
using GitGui.Application.Preferences;

namespace GitGui.App.ViewModels;

/// <summary>An entry of a row's group menu; <see cref="Items"/> makes it a submenu (Add to group ▸).</summary>
public sealed record RepositoryGroupMenuItem(string Header, ICommand? Command = null, object? Parameter = null)
{
    public IReadOnlyList<RepositoryGroupMenuItem>? Items { get; init; }

    public string AutomationName { get; init; } = Header;
}

/// <summary>Add (or move) <see cref="Path"/> to <see cref="Group"/>, or to a new group when it is null. <see cref="From"/> is its group now.</summary>
public sealed record RepositoryGroupTarget(string Path, string? Group, string? From = null);

/// <summary>
/// Filling and changing groups: the row menus'
/// Add to / Move to group and Remove from group, "Add &lt;repository&gt; to group…", New group, Rename and Delete. A recent row is
/// stored as its clone (main worktree), or as its own path when Git cannot say.
/// </summary>
public sealed class RepositoryGroupEditViewModel : ViewModelBase
{
    private readonly RepositoryGroupsViewModel _groups;
    private readonly IRepositoryGroupsWorkflow _workflow;
    private readonly WorktreeListViewModel _worktrees;
    private readonly OverlayViewModel _overlay;

    public RepositoryGroupEditViewModel(RepositoryGroupsViewModel groups, IRepositoryGroupsWorkflow workflow, WorktreeListViewModel worktrees, OverlayViewModel overlay, OperationStateViewModel state)
    {
        _groups = groups;
        _workflow = workflow;
        _worktrees = worktrees;
        _overlay = overlay;
        AddToCommand = new AsyncActionCommand(target => AddToAsync(target as RepositoryGroupTarget), state.Report);
        RemoveCommand = new AsyncActionCommand(path => RemoveAsync(path as string), state.Report);
        RenameCommand = new AsyncActionCommand(section => RenameAsync(section as RepositoryGroupSection), state.Report);
        DeleteCommand = new AsyncActionCommand(section => DeleteAsync(section as RepositoryGroupSection), state.Report);
        AddOpenCommand = new AsyncActionCommand(_ => AddOpenAsync(), state.Report, _ => Repository.HasRepository);
        NewGroupCommand = new AsyncActionCommand(_ => NewGroupAsync(), state.Report);
        Repository.PropertyChanged += OnRepositoryChanged;
        _worktrees.PropertyChanged += OnRepositoryChanged;
    }

    public RepositoryBarViewModel Repository => _groups.Repository;

    /// <summary>Parameter: a <see cref="RepositoryGroupTarget"/>. Adds or moves at once, or asks for the new group's name.</summary>
    public AsyncActionCommand AddToCommand { get; }

    /// <summary>Parameter: the grouped path. No confirmation: nothing on disk changes.</summary>
    public AsyncActionCommand RemoveCommand { get; }

    /// <summary>Parameter: a <see cref="RepositoryGroupSection"/>.</summary>
    public AsyncActionCommand RenameCommand { get; }

    /// <summary>Parameter: a <see cref="RepositoryGroupSection"/>. Asks first; the repositories are not changed on disk.</summary>
    public AsyncActionCommand DeleteCommand { get; }

    /// <summary>"Add &lt;repository&gt; to group…": the open repository, through the form with the group dropdown.</summary>
    public AsyncActionCommand AddOpenCommand { get; }

    /// <summary>The palette's "New repository group…": a new group with the open repository in it (an empty one without).</summary>
    public AsyncActionCommand NewGroupCommand { get; }

    /// <summary>Names the clone (what is stored), not the open worktree.</summary>
    public string AddOpenLabel => $"Add {_worktrees.CloneName} to group…";

    /// <summary>A row's group menu: Add to group ▸ (or Move to group ▸ for a member) each other group then New group…; Remove from group on members.</summary>
    public IReadOnlyList<RepositoryGroupMenuItem> MenuFor(string path, string? group)
    {
        var verb = group is null ? "Add to" : "Move to";
        var targets = _groups.GroupNames
            .Where(name => !string.Equals(name, group, StringComparison.OrdinalIgnoreCase))
            .Select(name => new RepositoryGroupMenuItem(name, AddToCommand, new RepositoryGroupTarget(path, name, group)) { AutomationName = $"{verb} {name}" })
            .Append(new RepositoryGroupMenuItem(RepositoryGroupForm.NewGroupChoice, AddToCommand, new RepositoryGroupTarget(path, null, group)) { AutomationName = $"{verb} a new group" })
            .ToArray();
        var add = new RepositoryGroupMenuItem($"{verb} group") { Items = targets };
        return group is null ? [add] : [add, new RepositoryGroupMenuItem("Remove from group", RemoveCommand, path)];
    }

    /// <summary>The clone a recent path belongs to: the open clone's main worktree, or what Git says, or the path itself.</summary>
    public async Task<string> CloneOfAsync(string path)
    {
        var openMain = _worktrees.Rows.FirstOrDefault(row => row.IsMain)?.Path;
        var inOpenClone = _worktrees.Rows.Any(row => string.Equals(row.Path, path, StringComparison.OrdinalIgnoreCase))
            || string.Equals(path, Repository.ActiveRoot, StringComparison.OrdinalIgnoreCase);
        return inOpenClone && openMain is not null ? openMain : await _worktrees.MainWorktreeOfAsync(path) ?? path;
    }

    private async Task AddToAsync(RepositoryGroupTarget? target)
    {
        if (target is null)
        {
            return;
        }

        var clone = target.From is null ? await CloneOfAsync(target.Path) : target.Path;
        if (target.Group is { } group)
        {
            var verb = target.From is null ? "Added" : "Moved";
            await _groups.ApplyAsync(_workflow.AddAsync(group, clone), $"{verb} {RepositoryGroupText.FolderName(clone)} to {group}.");
            return;
        }

        await CreateAsync(clone, choosing: false);
    }

    private async Task AddOpenAsync() => await CreateAsync(await CloneOfAsync(Repository.ActiveRoot), choosing: true);

    private async Task NewGroupAsync() => await CreateAsync(Repository.HasRepository ? await CloneOfAsync(Repository.ActiveRoot) : null, choosing: false);

    // Add to group… (choosing) and New group…: one form, a dropdown only when adding to an existing group is possible.
    private async Task CreateAsync(string? clone, bool choosing)
    {
        _groups.CloseMenu();
        var name = clone is null ? null : RepositoryGroupText.FolderName(clone);
        var form = new RepositoryGroupForm(_workflow.Groups, choosing);
        var (title, subtitle) = CreateText(clone, choosing);
        if (await _overlay.ShowAsync(RepositoryGroupForm.Dialog(title, subtitle, form, choosing ? "Add" : "Create group")) != DialogViewModel.Confirmed)
        {
            return;
        }

        var change = form.ChosenGroup is { } group ? _workflow.AddAsync(group, clone!) : _workflow.CreateAsync(form.Name, clone);
        var target = form.ChosenGroup ?? form.Name.Trim();
        await _groups.ApplyAsync(change, clone is null ? $"Created group {target}." : $"Added {name} to {target}.");
    }

    private (string Title, string Subtitle) CreateText(string? clone, bool choosing)
    {
        var current = clone is null ? null : RepositoryGroupList.GroupOf(_workflow.Groups, clone)?.Name;
        var title = choosing ? $"Add {RepositoryGroupText.FolderName(clone ?? "")} to a group" : "New repository group";
        var subtitle = current is not null ? $"{clone} is in {current} now; adding it to another group moves it."
            : clone is not null ? $"Adds {clone}." : "An empty group. Add repositories to it from the Repository menu.";
        return (title, subtitle);
    }

    private async Task RemoveAsync(string? path)
    {
        if (path is not null && RepositoryGroupList.GroupOf(_workflow.Groups, path) is { } group)
        {
            await _groups.ApplyAsync(_workflow.RemoveAsync(path), $"Removed {RepositoryGroupText.FolderName(path)} from {group.Name}.");
        }
    }

    private async Task RenameAsync(RepositoryGroupSection? section)
    {
        if (section is null)
        {
            return;
        }

        _groups.CloseMenu();
        var form = new RepositoryGroupForm(_workflow.Groups, choosing: false, renaming: section.Name);
        if (await _overlay.ShowAsync(RepositoryGroupForm.Dialog($"Rename group {section.Name}", null, form, "Rename")) == DialogViewModel.Confirmed)
        {
            await _groups.ApplyAsync(_workflow.RenameAsync(section.Name, form.Name), $"Renamed group {section.Name} to {form.Name.Trim()}.");
        }
    }

    private async Task DeleteAsync(RepositoryGroupSection? section)
    {
        if (section is null)
        {
            return;
        }

        _groups.CloseMenu();
        var dialog = new DialogViewModel($"Delete group {section.Name}?") { Subtitle = DeleteSubtitle(section.Members.Count) };
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Delete group", DialogViewModel.Confirmed, DialogButtonKind.Primary);
        if (await _overlay.ShowAsync(dialog) == DialogViewModel.Confirmed)
        {
            await _groups.ApplyAsync(_workflow.DeleteAsync(section.Name), $"Deleted group {section.Name}.");
        }
    }

    private void OnRepositoryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RepositoryBarViewModel.RepositoryName) or nameof(WorktreeListViewModel.Rows))
        {
            Raise(nameof(AddOpenLabel));
            AddOpenCommand.RaiseCanExecuteChanged();
        }
    }

    protected override void OnDisposed()
    {
        Repository.PropertyChanged -= OnRepositoryChanged;
        _worktrees.PropertyChanged -= OnRepositoryChanged;
    }

    public static string DeleteSubtitle(int count) => count switch
    {
        0 => "It has no repositories.",
        1 => "Its repository is not changed on disk.",
        _ => $"Its {count} repositories are not changed on disk."
    };
}
