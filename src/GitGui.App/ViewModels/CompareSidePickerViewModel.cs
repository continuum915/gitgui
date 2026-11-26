using CommunityToolkit.Mvvm.Input;
using GitGui.Application.Worktrees;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>One choice in a compare side picker: a worktree ("rounding · feature/limits") or a branch ("origin/main").</summary>
public sealed record CompareSideOption(CompareSideSpec Spec, string Title, string Detail)
{
    public bool IsWorktree => Spec.IsWorktree;

    /// <summary>The name in the diff pill and notes: a worktree's folder name, or the branch name.</summary>
    public string Short { get; init; } = Title;

    public static CompareSideOption For(GitWorktree worktree, bool isOpen) => new(
        CompareSideSpec.Worktree(worktree.Path),
        $"{worktree.FolderName} · {worktree.Branch ?? (worktree.HeadId.Length >= 7 ? worktree.HeadId[..7] : "no commits")}",
        isOpen ? "open worktree" : "worktree")
    {
        Short = worktree.FolderName
    };

    public static CompareSideOption For(GitBranch branch) =>
        new(CompareSideSpec.Branch(branch.FullRef), branch.Name, branch.IsRemote ? "remote branch" : "branch");

    /// <summary>Same side: worktree folders compare as paths (any case, either slash), branches by full ref.</summary>
    public bool Matches(CompareSideSpec? other) =>
        other is not null && other.Kind == Spec.Kind
        && (Spec.IsWorktree ? WorktreePaths.Same(Spec.Value, other.Value) : Spec.Value == other.Value);
}

/// <summary>
/// The A or B picker in the Compare header: the clone's worktrees, then its branches, narrowed by a filter. Choosing a row
/// closes the popup and raises <see cref="Chosen"/>.
/// </summary>
public sealed class CompareSidePickerViewModel : ViewModelBase
{
    private IReadOnlyList<CompareSideOption> _options = [];
    private CompareSideOption? _selected;
    private string _filter = string.Empty;
    private bool _isOpen;

    public CompareSidePickerViewModel(string label)
    {
        Label = label;
        ChooseCommand = new RelayCommand<CompareSideOption>(Choose);
        OpenCommand = new RelayCommand(() => IsOpen = !IsOpen);
    }

    /// <summary>Raised when the user picks a row (not when the side is set in code).</summary>
    public event EventHandler? Chosen;

    /// <summary>"A" or "B".</summary>
    public string Label { get; }

    public IRelayCommand<CompareSideOption> ChooseCommand { get; }

    public IRelayCommand OpenCommand { get; }

    public IReadOnlyList<CompareSideOption> Options
    {
        get => _options;
        set
        {
            _options = value;
            Raise(nameof(Worktrees));
            Raise(nameof(Branches));
        }
    }

    public IReadOnlyList<CompareSideOption> Worktrees => Shown(worktrees: true);

    public IReadOnlyList<CompareSideOption> Branches => Shown(worktrees: false);

    public string Filter
    {
        get => _filter;
        set
        {
            if (SetField(ref _filter, value ?? string.Empty))
            {
                Raise(nameof(Worktrees));
                Raise(nameof(Branches));
            }
        }
    }

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (SetField(ref _isOpen, value) && !value)
            {
                Filter = string.Empty;
            }
        }
    }

    public CompareSideOption? Selected
    {
        get => _selected;
        set
        {
            if (SetField(ref _selected, value))
            {
                Raise(nameof(Text));
                Raise(nameof(HasSide));
                Raise(nameof(IsWorktree));
                Raise(nameof(ShortText));
            }
        }
    }

    public bool HasSide => _selected is not null;

    public bool IsWorktree => _selected?.IsWorktree == true;

    /// <summary>The button's text: the side, or a prompt for B.</summary>
    public string Text => _selected?.Title ?? "Choose what to compare with";

    /// <summary>The side's short name for the diff pill and notes.</summary>
    public string ShortText => _selected?.Short ?? Label;

    /// <summary>The option for <paramref name="spec"/>, or null when it is not on offer (a removed worktree or branch).</summary>
    public CompareSideOption? Find(CompareSideSpec? spec) => _options.FirstOrDefault(option => option.Matches(spec));

    private IReadOnlyList<CompareSideOption> Shown(bool worktrees) => _options
        .Where(option => option.IsWorktree == worktrees && option.Title.Contains(_filter.Trim(), StringComparison.OrdinalIgnoreCase))
        .ToArray();

    private void Choose(CompareSideOption? option)
    {
        if (option is null)
        {
            return;
        }

        Selected = option;
        IsOpen = false;
        Chosen?.Invoke(this, EventArgs.Empty);
    }
}
