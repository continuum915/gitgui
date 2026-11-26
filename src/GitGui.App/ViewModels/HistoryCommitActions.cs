using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GitGui.App.ViewModels;

/// <summary>The commit-action dialogs History's rows open: the revert confirmation and the reset dialog.</summary>
public sealed record CommitActionDialogs(RevertViewModel Revert, ResetViewModel Reset) : IDisposable
{
    public void Dispose()
    {
        Revert.Dispose();
        Reset.Dispose();
    }
}

/// <summary>
/// History's commit actions: Revert… and Reset &lt;branch&gt; to here… for a row,
/// with the reason each is dimmed. A command's parameter is the row; without one it acts on the selected commit (the
/// context menu and the palette). The menu's labels and tooltips follow the selected commit.
/// </summary>
public sealed class HistoryCommitActions : ObservableObject
{
    private readonly HistoryViewModel _history;
    private readonly CommitActionDialogs _dialogs;
    private string? _reveal;

    public HistoryCommitActions(HistoryViewModel history, CommitActionDialogs dialogs)
    {
        _history = history;
        _dialogs = dialogs;
        RevertCommand = new RelayCommand<CommitRowViewModel?>(
            row => _dialogs.Revert.ShowCommand.Execute(Row(row)!.Summary.Id),
            row => RevertReason(Row(row)) is null);
        ResetCommand = new RelayCommand<CommitRowViewModel?>(
            row => _dialogs.Reset.ShowCommand.Execute(new ResetTarget(Row(row)!.Summary.Id, Row(row)!.Hash, Row(row)!.Subject)),
            row => ResetReason(Row(row)) is null);
        history.PropertyChanged += OnChanged;
        dialogs.Revert.PropertyChanged += OnChanged;
        dialogs.Reset.PropertyChanged += OnChanged;
        history.PageLoaded += (_, _) => SelectRevealed();
    }

    public IRelayCommand<CommitRowViewModel?> RevertCommand { get; }

    public IRelayCommand<CommitRowViewModel?> ResetCommand { get; }

    /// <summary>"Reset main to here…" ("Reset HEAD to here…" when detached).</summary>
    public string ResetLabel => $"Reset {_dialogs.Reset.Branch} to here…";

    /// <summary>The menu item's tooltip for the selected commit: why it is dimmed, or what it does.</summary>
    public string RevertTooltip => RevertReason(_history.SelectedCommit)
        ?? "Add a new commit that undoes this commit's changes. The safe way to undo something already pushed.";

    public string ResetTooltip => ResetReason(_history.SelectedCommit)
        ?? $"Move {_dialogs.Reset.Branch} to this commit. You choose what happens to the changes of the commits that leave.";

    public string? RevertReason(CommitRowViewModel? row) => _dialogs.Revert.Hint ?? (row is null ? "Select a commit first" : null);

    public string? ResetReason(CommitRowViewModel? row) => row is null ? _dialogs.Reset.Hint ?? "Select a commit first" : _dialogs.Reset.Reason(row.Summary.Id);

    /// <summary>
    /// Selects <paramref name="headId"/>'s row once History lists HEAD at that commit (after a reset or its Undo moved it
    /// there). Until then the list in view is the one from before; it may have the commit too, but is about to be replaced.
    /// </summary>
    public void Reveal(string headId)
    {
        _reveal = headId;
        SelectRevealed();
    }

    private void SelectRevealed()
    {
        // History lists HEAD first, so the list starts at the commit once it was read again.
        if (_reveal is not null && _history.Commits.FirstOrDefault() is { } first && first.Summary.Id == _reveal)
        {
            _reveal = null;
            _history.SelectedCommit = first;
        }
    }

    private CommitRowViewModel? Row(CommitRowViewModel? row) => row ?? _history.SelectedCommit;

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HistoryViewModel.SelectedCommit) or nameof(RevertViewModel.Hint) or nameof(ResetViewModel.Branch))
        {
            RevertCommand.NotifyCanExecuteChanged();
            ResetCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(ResetLabel));
            OnPropertyChanged(nameof(RevertTooltip));
            OnPropertyChanged(nameof(ResetTooltip));
        }
    }
}
