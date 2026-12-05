using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GitGui.App.ViewModels;

/// <summary>
/// History's Create tag… for a row (its context menu, the commit header and the palette), with the reason it is dimmed. The
/// command's parameter is the row; without one it acts on the selected commit. Set by the shell, which owns the tag list.
/// </summary>
public sealed class HistoryTagActions : ObservableObject
{
    private readonly HistoryViewModel _history;
    private readonly TagCreateViewModel _create;

    public HistoryTagActions(HistoryViewModel history, TagCreateViewModel create)
    {
        _history = history;
        _create = create;
        CreateCommand = new RelayCommand<CommitRowViewModel?>(
            row => _create.ShowCommand.Execute(Target(Row(row)!)),
            row => Reason(Row(row)) is null);
        history.PropertyChanged += OnChanged;
        create.PropertyChanged += OnChanged;
    }

    public IRelayCommand<CommitRowViewModel?> CreateCommand { get; }

    /// <summary>The menu item's tooltip for the selected commit: why it is dimmed, or what it does.</summary>
    public string CreateTooltip => Reason(_history.SelectedCommit) ?? "Name this commit with a tag, such as a release version.";

    public string? Reason(CommitRowViewModel? row) => _create.Hint ?? (row is null ? "Select a commit first" : null);

    public static TagTarget Target(CommitRowViewModel row) => new(row.Summary.Id, row.Summary.ShortId, row.Summary.Subject);

    private CommitRowViewModel? Row(CommitRowViewModel? row) => row ?? _history.SelectedCommit;

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HistoryViewModel.SelectedCommit) or nameof(TagCreateViewModel.Hint))
        {
            CreateCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(CreateTooltip));
        }
    }
}
