using CommunityToolkit.Mvvm.Input;
using GitGui.Application.Compare;
using GitGui.Application.Worktrees;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// What Compare compares: the A and B pickers, Swap and "Include uncommitted changes". A starts as the open worktree; B is
/// remembered while the same repository stays open. Raises <see cref="Changed"/> whenever the request
/// changes.
/// </summary>
public sealed class CompareSidesViewModel : ViewModelBase
{
    private readonly ICompareWorkflow _workflow;
    private Guid? _session;
    private CompareSideSpec? _wantA;
    private CompareSideSpec? _wantB;
    private bool _includeUncommitted = true;
    private string? _message;

    public CompareSidesViewModel(ICompareWorkflow workflow)
    {
        _workflow = workflow;
        A = new CompareSidePickerViewModel("A");
        B = new CompareSidePickerViewModel("B");
        A.Chosen += OnChosen;
        B.Chosen += OnChosen;
        SwapCommand = new RelayCommand(Swap);
        CompareWithWorktreeCommand = new RelayCommand<string>(path => Open(path is null ? null : CompareSideSpec.Worktree(path)));
        CompareWithBranchCommand = new RelayCommand<string>(fullRef => Open(fullRef is null ? null : CompareSideSpec.Branch(fullRef)));
        PickBCommand = new RelayCommand(() => Open(null, pickB: true));
    }

    public event EventHandler? Changed;

    /// <summary>An entry point asked for Compare to be shown (the workspace switches mode).</summary>
    public event EventHandler? ShowRequested;

    /// <summary>A worktree row's compare hover and the palette: B = that worktree's folder.</summary>
    public IRelayCommand<string> CompareWithWorktreeCommand { get; }

    /// <summary>A branch row's compare hover: B = that full ref.</summary>
    public IRelayCommand<string> CompareWithBranchCommand { get; }

    /// <summary>"Compare with worktree…" / "Compare with branch…" in the palette: shows Compare with B's picker open.</summary>
    public IRelayCommand PickBCommand { get; }

    public CompareSidePickerViewModel A { get; }

    public CompareSidePickerViewModel B { get; }

    public IRelayCommand SwapCommand { get; }

    /// <summary>On by default, one setting for both sides.</summary>
    public bool IncludeUncommitted
    {
        get => _includeUncommitted;
        set
        {
            if (SetField(ref _includeUncommitted, value))
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>The toggle only matters when a side is a worktree.</summary>
    public bool ShowsUncommittedToggle => A.IsWorktree || B.IsWorktree;

    /// <summary>Why the pickers are empty (Git could not list worktrees or branches).</summary>
    public string? Message
    {
        get => _message;
        private set => SetField(ref _message, value);
    }

    /// <summary>A and B name the same worktree or branch.</summary>
    public bool IsSame => A.Selected is { } a && a.Matches(B.Selected?.Spec);

    /// <summary>The read to run, or null until both sides are chosen (or when they are the same).</summary>
    public CompareRequest? Request => _session is { } session && A.Selected is { } a && B.Selected is { } b && !IsSame
        ? new CompareRequest(session, a.Spec, b.Spec, _includeUncommitted)
        : null;

    /// <summary>
    /// Reloads the worktrees and branches on offer. Another repository forgets B and puts A back on the open worktree; the same
    /// one keeps both sides while they still exist.
    /// </summary>
    public async Task LoadAsync(CancellationToken token)
    {
        var options = await _workflow.OptionsAsync(token);
        if (IsDisposed || token.IsCancellationRequested)
        {
            return;
        }

        var session = _workflow.CurrentSessionId;
        if (session != _session)
        {
            _session = session;
            _wantA = null;
            _wantB = null;
        }

        Message = options?.Message;
        var offered = options is null ? [] : Offer(options);
        A.Options = offered;
        B.Options = offered;
        _wantA ??= options is null ? null : CompareSideSpec.Worktree(options.OpenRoot);
        Apply();
    }

    /// <summary>An entry point chose B (a worktree row, a branch row, the palette); A stays as it is.</summary>
    public void ChooseB(CompareSideSpec spec)
    {
        // Chosen for the repository open now, even before Compare has loaded its options for it.
        if (_session != _workflow.CurrentSessionId)
        {
            _session = _workflow.CurrentSessionId;
            _wantA = null;
        }

        _wantB = spec;
        Apply();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // The open worktree is always offered first, even when Git could not list the worktrees.
    /// <summary>Esc: closes an open A or B picker. Returns whether one was open.</summary>
    public bool ClosePickers()
    {
        var open = A.IsOpen || B.IsOpen;
        A.IsOpen = false;
        B.IsOpen = false;
        return open;
    }

    private void Open(CompareSideSpec? b, bool pickB = false)
    {
        if (b is not null)
        {
            ChooseB(b);
        }

        ShowRequested?.Invoke(this, EventArgs.Empty);
        B.IsOpen = pickB;
    }

    private static CompareSideOption[] Offer(CompareOptions options)
    {
        var open = options.Worktrees.FirstOrDefault(worktree => WorktreePaths.Same(worktree.Path, options.OpenRoot)) is { } listed
            ? CompareSideOption.For(listed, isOpen: true)
            : new CompareSideOption(CompareSideSpec.Worktree(options.OpenRoot), new GitWorktree(options.OpenRoot, string.Empty, null).FolderName, "open worktree");
        return
        [
            open,
            .. options.Worktrees.Where(worktree => !WorktreePaths.Same(worktree.Path, options.OpenRoot)).Select(worktree => CompareSideOption.For(worktree, isOpen: false)),
            .. options.Branches.Select(CompareSideOption.For)
        ];
    }

    private void Apply()
    {
        A.Selected = A.Find(_wantA);
        B.Selected = B.Find(_wantB);
        Raise(nameof(ShowsUncommittedToggle));
        Raise(nameof(IsSame));
    }

    private void Swap()
    {
        (_wantA, _wantB) = (_wantB, _wantA);
        Apply();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnChosen(object? sender, EventArgs e)
    {
        _wantA = A.Selected?.Spec;
        _wantB = B.Selected?.Spec;
        Apply();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnDisposed()
    {
        A.Chosen -= OnChosen;
        B.Chosen -= OnChosen;
        A.Dispose();
        B.Dispose();
    }
}
