using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GitGui.App.ViewModels;

/// <summary>
/// History's branch action: Create branch here… for a row, with the reason
/// it is dimmed. The command's parameter is the row; without one it acts on the selected commit (the context menu and the
/// palette). Set as <see cref="HistoryViewModel.BranchActions"/> by <see cref="FollowUps"/>.
/// </summary>
public sealed class HistoryBranchActions : ObservableObject
{
    private readonly HistoryViewModel _history;
    private readonly BranchCreateAtViewModel _createAt;

    public HistoryBranchActions(HistoryViewModel history, BranchCreateAtViewModel createAt)
    {
        _history = history;
        _createAt = createAt;
        CreateCommand = new RelayCommand<CommitRowViewModel?>(
            row => _createAt.ShowCommand.Execute(Row(row)!.Summary),
            row => Reason(Row(row)) is null);
        history.PropertyChanged += OnChanged;
        createAt.PropertyChanged += OnChanged;
    }

    public IRelayCommand<CommitRowViewModel?> CreateCommand { get; }

    /// <summary>The menu item's tooltip for the selected commit: why it is dimmed, or what it does.</summary>
    public string CreateTooltip => Reason(_history.SelectedCommit)
        ?? "Create a branch that starts at this commit, or at a tag or remote branch on it.";

    public string? Reason(CommitRowViewModel? row) => _createAt.Hint ?? (row is null ? "Select a commit first" : null);

    private CommitRowViewModel? Row(CommitRowViewModel? row) => row ?? _history.SelectedCommit;

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HistoryViewModel.SelectedCommit) or nameof(BranchCreateAtViewModel.Hint))
        {
            CreateCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(CreateTooltip));
        }
    }
}
