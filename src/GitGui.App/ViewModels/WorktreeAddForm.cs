using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// One branch the Add worktree dialog can check out: a free local branch, a remote branch (a new local branch tracking it),
/// or a new branch from the current one. A local branch another worktree holds is listed but cannot be chosen.
/// </summary>
public sealed partial class WorktreeBranchOption : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public WorktreeBranchOption(string label, string detail, WorktreeBranchMode mode, string branch)
    {
        Label = label;
        Detail = detail;
        Mode = mode;
        Branch = branch;
    }

    public string Label { get; }

    public string Detail { get; }

    public WorktreeBranchMode Mode { get; }

    /// <summary>The local branch the worktree will have checked out.</summary>
    public string Branch { get; }

    /// <summary>Where a new branch starts (a branch name, or the remote branch it tracks).</summary>
    public string? StartPoint { get; init; }

    /// <summary>The worktree that already has this branch, which makes it unusable here.</summary>
    public string? HeldBy { get; init; }

    public bool IsUsable => HeldBy is null;

    public string? Problem => HeldBy is { } path ? $"{Branch} is checked out in the worktree at {path}. Open that worktree from the WORKTREES list instead." : null;

    /// <summary>The last part of the branch name, for the default folder ("limits" for feature/limits).</summary>
    public string Leaf => Branch[(Branch.LastIndexOf('/') + 1)..];

    public string Command(string path) => Mode switch
    {
        WorktreeBranchMode.Existing => $"git worktree add -- {path} {Branch}",
        WorktreeBranchMode.New => $"git worktree add -b {Branch} -- {path} {StartPoint}",
        _ => $"git worktree add --track -b {Branch} -- {path} {StartPoint}"
    };

    public GitWorktreeAdd ToAdd(string path) => new(path, Branch, Mode, StartPoint);
}

/// <summary>
/// Body of the "Add worktree" dialog: a branch filter with its options, then the Location and Folder name of
/// <see cref="CreateTargetForm"/>. The folder follows the chosen branch ("ledger-service.limits") until edited.
/// </summary>
public sealed partial class WorktreeAddForm : CreateTargetForm
{
    private readonly Func<string, IReadOnlyList<WorktreeBranchOption>> _find;
    private IReadOnlyList<WorktreeBranchOption> _options = [];
    private readonly string _clone;
    private bool _nameEdited;

    [ObservableProperty]
    private string _filter = string.Empty;

    /// <summary>Open the new worktree in this window once it is added.</summary>
    [ObservableProperty]
    private bool _openIt = true;

    /// <param name="mainRoot">The clone's main worktree: new worktrees go beside it, named after it.</param>
    public WorktreeAddForm(string mainRoot, Func<string, IReadOnlyList<WorktreeBranchOption>> options, Func<string, string, CreateTarget> inspect, Action submit, Action<Exception> report)
        : base(Parent(mainRoot), inspect, submit, report)
    {
        _clone = SidebarBranchRow.FolderName(mainRoot);
        _find = options;
        ChooseCommand = new RelayCommand<WorktreeBranchOption>(Choose);
        Refresh();
    }

    /// <summary>The branches matching the filter.</summary>
    public IReadOnlyList<WorktreeBranchOption> Options => _options;

    public WorktreeBranchOption? Selected { get; private set; }

    /// <summary>Parameter: the option clicked.</summary>
    public IRelayCommand<WorktreeBranchOption> ChooseCommand { get; }

    public override bool CanSubmit => Selected is { IsUsable: true } && Target.IsUsable;

    public override string? Problem => Selected?.Problem ?? (Selected is null && Filter.Trim().Length > 0 ? "No branch matches. Type a new branch name, or pick one from the list." : base.Problem);

    public override string Command => Selected?.Command(Target.Path) ?? "git worktree add";

    protected override void OnFolderNameTyped(string value) => _nameEdited = value.Trim().Length > 0;

    // The folder holding the main worktree. A drive root keeps its separator ("J:\" for J:\ledger): "J:" alone is the
    // current folder on J, not its root.
    private static string Parent(string path)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(path);
        return Path.GetDirectoryName(trimmed) is { Length: > 0 } parent ? parent : trimmed;
    }

    partial void OnFilterChanged(string value) => Refresh();

    private void Refresh()
    {
        var filter = Filter.Trim();
        _options = _find(filter);
        OnPropertyChanged(nameof(Options));
        Choose(_options.FirstOrDefault(option => option.Label == filter || option.Branch == filter)
            ?? _options.FirstOrDefault(option => option.IsUsable)
            ?? _options.FirstOrDefault());
    }

    private void Choose(WorktreeBranchOption? option)
    {
        foreach (var each in _options)
        {
            each.IsSelected = ReferenceEquals(each, option);
        }

        Selected = option;
        OnPropertyChanged(nameof(Selected));
        if (!_nameEdited && option is not null)
        {
            IsFillingName = true;
            FolderName = $"{_clone}.{option.Leaf}";
            IsFillingName = false;
        }

        Update();
    }
}
