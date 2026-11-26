using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.App.Commands;

namespace GitGui.App.ViewModels;

/// <summary>A branch in the picker. A local row switches; a remote row checks the branch out as a local tracking branch.</summary>
public sealed partial class PickerBranchRow : ObservableObject
{
    [ObservableProperty]
    private bool _isHighlighted;

    public PickerBranchRow(BranchRowViewModel row, string? openRoot)
    {
        Row = row;
        WorktreeName = row.Branch.WorktreePath is { } path ? SidebarBranchRow.ShortWorktreeName(path, openRoot) : null;
    }

    public BranchRowViewModel Row { get; }

    public string Name => Row.Name;

    public bool IsCurrent => Row.IsCurrent;

    public bool IsRemote => Row.Branch.IsRemote;

    public bool IsHeldElsewhere => Row.Branch.IsCheckedOutElsewhere;

    public string? WorktreeName { get; }

    /// <summary>What a remote row does: "→ feature/limits". Null for local rows.</summary>
    public string? Hint => Row.Target?.Hint;

    public string Tooltip => Row.Branch.WorktreePath is { } path
        ? $"{Name} is checked out in the worktree at {path}. A branch can be checked out in only one worktree at a time. Choose it to open that worktree."
        : Row.Target is { } target
            ? $"{Row.Meta}\nAs of the last fetch. Choose it to create {target.LocalName}, tracking {Name}, and switch to it."
            : $"{Row.Meta}\n{Row.Tracking}";
}

/// <summary>
/// The branch picker's filter and keyboard model (design §3): one box that filters by subsequence and, when the text is
/// a new valid name, offers "Create &lt;name&gt; from &lt;current&gt;". ↑/↓ move the highlight over the rows (matching local
/// branches, matching remote branches, then the create row) and Enter activates it. Remote branches a local branch already
/// tracks are left out: choosing one would only switch to a row already shown. Data and actions come from the picker.
/// </summary>
public sealed class BranchFilterViewModel : ViewModelBase
{
    private readonly RepositoryBarViewModel _repository;
    private string _filter = string.Empty;
    private IReadOnlyList<PickerBranchRow> _local = [];
    private IReadOnlyList<PickerBranchRow> _remote = [];
    private int _highlight;

    public BranchFilterViewModel(BranchesViewModel branches, RepositoryBarViewModel repository, OperationStateViewModel state)
    {
        Branches = branches;
        _repository = repository;
        ActivateCommand = new AsyncActionCommand(item => ActivateAsync(item), state.Report);
        ActivateHighlightedCommand = new AsyncActionCommand(_ => ActivateAsync(Highlighted), state.Report);
        Branches.Local.CollectionChanged += OnListChanged;
        Branches.Remote.CollectionChanged += OnListChanged;
        Branches.PropertyChanged += OnBranchesChanged;
    }

    public BranchesViewModel Branches { get; }

    /// <summary>Parameter: a <see cref="PickerBranchRow"/>, or the filter text's create row (any other value).</summary>
    public AsyncActionCommand ActivateCommand { get; }

    public AsyncActionCommand ActivateHighlightedCommand { get; }

    public string Filter
    {
        get => _filter;
        set
        {
            if (SetField(ref _filter, value ?? string.Empty))
            {
                Rebuild();
            }
        }
    }

    public IReadOnlyList<PickerBranchRow> Local => _local;

    public IReadOnlyList<PickerBranchRow> Remote => _remote;

    public bool HasLocal => _local.Count > 0;

    public bool HasRemote => _remote.Count > 0;

    /// <summary>
    /// The trimmed filter when it would make a new branch: valid-looking, not an existing name, and not the name of a remote
    /// branch without its remote (typing "feature/x" means origin/feature/x, not a new branch from here).
    /// </summary>
    public string? CreateName => BranchNames.LooksValid(_filter.Trim()) && !Branches.Local.Concat(Branches.Remote).Any(row => row.Name == _filter.Trim() || row.Branch.ShortName == _filter.Trim())
        ? _filter.Trim()
        : null;

    public bool HasCreate => CreateName is not null;

    public string CreateLabel => $"Create {CreateName} from {_repository.Branch}";

    /// <summary>The create row comes after the matching branches, local and remote, so Enter prefers an existing branch.</summary>
    public bool IsCreateHighlighted => HasCreate && _highlight == _local.Count + _remote.Count;

    /// <summary>Nothing matches and the text is not a usable new name: show what names may contain.</summary>
    public bool ShowsNameHint => _filter.Trim().Length > 0 && !HasCreate && _local.Count == 0 && _remote.Count == 0;

    private object? Highlighted => _highlight < _local.Count ? _local[_highlight]
        : _highlight < _local.Count + _remote.Count ? _remote[_highlight - _local.Count]
        : CreateName;

    private int ActionableCount => _local.Count + _remote.Count + (HasCreate ? 1 : 0);

    /// <summary>Moves the highlight by <paramref name="delta"/> rows, stopping at the ends.</summary>
    public void Move(int delta) => SetHighlight(Math.Clamp(_highlight + delta, 0, Math.Max(0, ActionableCount - 1)));

    /// <summary>Case-insensitive subsequence match: "ftl" matches "feature/transfer-limits".</summary>
    public static bool Matches(string name, string filter)
    {
        var at = 0;
        foreach (var c in filter.Trim())
        {
            at = name.IndexOf(c.ToString(), at, StringComparison.OrdinalIgnoreCase) + 1;
            if (at == 0)
            {
                return false;
            }
        }

        return true;
    }

    private Task ActivateAsync(object? item) => item switch
    {
        PickerBranchRow { Row.Target: { } target } => Branches.Actions.CheckOutRemoteCommand.ExecuteAsync(target),
        PickerBranchRow { Row.Branch.WorktreePath: { } path } => OpenWorktreeAsync(path),
        PickerBranchRow { IsCurrent: true } => Close(),
        PickerBranchRow row => Branches.Actions.SwitchCommand.ExecuteAsync(row.Row),
        string or null when CreateName is { } name => CreateAsync(name),
        _ => Task.CompletedTask
    };

    private Task CreateAsync(string name)
    {
        Branches.Actions.NewBranchName = name;
        Branches.Actions.SwitchToNew = true;
        return Branches.Actions.CreateCommand.ExecuteAsync(null);
    }

    private async Task OpenWorktreeAsync(string path)
    {
        await Close();
        await _repository.OpenRecentCommand.ExecuteAsync(path);
    }

    private Task Close()
    {
        Branches.IsOpen = false;
        return Task.CompletedTask;
    }

    private void Rebuild()
    {
        var root = _repository.ActiveRoot;
        _local = Branches.Local.Where(row => Matches(row.Name, _filter)).Select(row => new PickerBranchRow(row, root)).ToArray();
        _remote = Branches.Remote.Where(row => row.Target?.TrackedBy is null && Matches(row.Name, _filter)).Select(row => new PickerBranchRow(row, root)).ToArray();
        foreach (var name in new[] { nameof(Local), nameof(Remote), nameof(HasLocal), nameof(HasRemote), nameof(CreateName), nameof(HasCreate), nameof(CreateLabel), nameof(ShowsNameHint) })
        {
            Raise(name);
        }

        SetHighlight(0, force: true);
    }

    private void SetHighlight(int index, bool force = false)
    {
        if (index == _highlight && !force)
        {
            return;
        }

        _highlight = index;
        for (var i = 0; i < _local.Count; i++)
        {
            _local[i].IsHighlighted = i == _highlight;
        }

        for (var i = 0; i < _remote.Count; i++)
        {
            _remote[i].IsHighlighted = _local.Count + i == _highlight;
        }

        Raise(nameof(IsCreateHighlighted));
    }

    private void OnListChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    // Opening starts from an empty filter.
    private void OnBranchesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BranchesViewModel.IsOpen) && Branches.IsOpen)
        {
            _filter = string.Empty;
            Raise(nameof(Filter));
            Rebuild();
        }
    }

    protected override void OnDisposed()
    {
        Branches.Local.CollectionChanged -= OnListChanged;
        Branches.Remote.CollectionChanged -= OnListChanged;
        Branches.PropertyChanged -= OnBranchesChanged;
    }
}

/// <summary>A quick local check before offering "Create"; Git (check-ref-format) still decides when creating.</summary>
public static class BranchNames
{
    public static bool LooksValid(string name) =>
        name.Length > 0 && name.All(Allowed) && !BadEnds(name) && !BadSequences.Any(text => name.Contains(text, StringComparison.Ordinal));

    private static readonly string[] BadSequences = ["..", "//", "/."];

    private static bool Allowed(char c) => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or '/';

    private static bool BadEnds(string name) =>
        name[0] is '-' or '/' or '.' || name[^1] is '/' or '.' || name.EndsWith(".lock", StringComparison.Ordinal);
}
