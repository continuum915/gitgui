using System.ComponentModel;
using GitGui.App.Commands;
using CommunityToolkit.Mvvm.Input;

namespace GitGui.App.ViewModels;

/// <summary>A recent repository in the picker: folder name and full path.</summary>
public sealed record RecentRepositoryRow(string Path)
{
    /// <summary>The row's context menu: Add to group.</summary>
    public IReadOnlyList<RepositoryGroupMenuItem> Menu { get; init; } = [];

    private static readonly char[] Separators = ['\\', '/'];

    /// <summary>The last folder in the path (the path itself for a drive root).</summary>
    public string Name
    {
        get
        {
            var trimmed = Path.TrimEnd(Separators);
            var name = trimmed[(trimmed.LastIndexOfAny(Separators) + 1)..];
            return name.Length > 0 ? name : Path;
        }
    }
}

/// <summary>
/// The toolbar's repository picker popup (design §2): the open clone and its worktrees, the repository groups and recent repositories
/// (<see cref="Lists"/>), and "Open repository…", which asks for a path in a dialog.
/// </summary>
public sealed class RepositoryPickerViewModel : ViewModelBase
{
    public const string OpenResult = "open";

    private readonly OverlayViewModel _overlay;
    private readonly OperationStateViewModel _state;
    private bool _isOpen;

    public RepositoryPickerViewModel(RepositoryBarViewModel repository, OverlayViewModel overlay, OperationStateViewModel state, RepositoryCreateViewModel create, RepositoryMenuListsViewModel lists)
    {
        Repository = repository;
        Create = create;
        Lists = lists;
        Create.Showing += OnCreateShowing;
        Worktrees.Actions.Add.Showing += OnCreateShowing;
        Lists.Groups.Opening += OnCreateShowing;
        Worktrees.PropertyChanged += OnWorktreesChanged;
        _overlay = overlay;
        _state = state;
        Repository.PropertyChanged += OnRepositoryChanged;
        ToggleCommand = new RelayCommand(() => IsOpen = !IsOpen);
        CloseCommand = new RelayCommand(() => IsOpen = false);
        OpenRecentCommand = new RelayCommand<RecentRepositoryRow>(OpenRecent);
        OpenWorktreeCommand = new RelayCommand<WorktreeRow>(row =>
        {
            IsOpen = false;
            Worktrees.OpenCommand.Execute(row);
        });
        ShowOpenDialogCommand = new AsyncActionCommand(_ => ShowOpenDialogAsync(), state.Report);
    }

    public RepositoryBarViewModel Repository { get; }

    /// <summary>Clone repository… and New repository….</summary>
    public RepositoryCreateViewModel Create { get; }

    /// <summary>The repository groups and the recent repositories.</summary>
    public RepositoryMenuListsViewModel Lists { get; }

    /// <summary>The open clone's worktrees (owned by the sidebar's lists; the menu only shows them).</summary>
    public WorktreeListViewModel Worktrees => Lists.Worktrees;

    /// <summary>Opening the menu refreshes the groups (missing folders, the open marker) and the recents.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (SetField(ref _isOpen, value) && value)
            {
                Lists.Update();
            }
        }
    }

    public string AddWorktreeLabel => $"Add worktree to {Worktrees.CloneName}…";

    /// <summary>Parameter: a <see cref="WorktreeRow"/> of the open clone. Closes the menu and opens it.</summary>
    public IRelayCommand<WorktreeRow> OpenWorktreeCommand { get; }

    public IRelayCommand ToggleCommand { get; }

    public IRelayCommand CloseCommand { get; }

    public IRelayCommand<RecentRepositoryRow> OpenRecentCommand { get; }

    /// <summary>Closes the popup and asks for a path; a failed open shows an error toast.</summary>
    public AsyncActionCommand ShowOpenDialogCommand { get; }

    private void OpenRecent(RecentRepositoryRow? row)
    {
        IsOpen = false;
        if (row is not null)
        {
            Repository.OpenRecentCommand.Execute(row.Path);
        }
    }

    private async Task ShowOpenDialogAsync()
    {
        IsOpen = false;
        DialogViewModel? dialog = null;
        var form = new OpenRepositoryForm(Repository.ActiveRoot, () => dialog?.Close(OpenResult), _state.Report);
        dialog = new DialogViewModel("Open repository") { Subtitle = "Choose any folder inside a Git repository.", Body = form };
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Open", OpenResult, DialogButtonKind.Primary);

        if (await _overlay.ShowAsync(dialog) == OpenResult && !string.IsNullOrWhiteSpace(form.Path))
        {
            await Repository.OpenWhenIdleAsync(form.Path.Trim());
        }
    }

    private void OnRepositoryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RepositoryBarViewModel.RepositoryName))
        {
            Raise(nameof(AddWorktreeLabel));
        }
    }

    private void OnWorktreesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorktreeListViewModel.Rows))
        {
            Raise(nameof(AddWorktreeLabel));
        }
    }

    private void OnCreateShowing(object? sender, EventArgs e) => IsOpen = false;

    protected override void OnDisposed()
    {
        Repository.PropertyChanged -= OnRepositoryChanged;
        Create.Showing -= OnCreateShowing;
        Worktrees.Actions.Add.Showing -= OnCreateShowing;
        Lists.Groups.Opening -= OnCreateShowing;
        Worktrees.PropertyChanged -= OnWorktreesChanged;
        Create.Dispose();
        Lists.Dispose();
    }
}
