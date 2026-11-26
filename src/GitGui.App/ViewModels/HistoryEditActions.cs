using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// History's row actions: Reword…, Squash into previous…, Drop… and Edit commits
/// from here…, each opening the plan editor with the range reaching the commit and its action set. A command's parameter
/// is the row; without one it acts on the selected commit (the context menu and the palette).
/// </summary>
public sealed class HistoryEditActions
{
    private readonly HistoryViewModel _history;
    private readonly RebasePlanViewModel _edit;
    private readonly List<IRelayCommand> _commands = [];

    public HistoryEditActions(HistoryViewModel history, RebasePlanViewModel edit)
    {
        _history = history;
        _edit = edit;
        RewordCommand = Command(RebaseAction.Reword);
        SquashCommand = Command(RebaseAction.Squash);
        DropCommand = Command(RebaseAction.Drop);
        EditFromHereCommand = Command(null);
        history.PropertyChanged += OnChanged;
        history.Commits.CollectionChanged += OnCommitsChanged;
        edit.PropertyChanged += OnChanged;
    }

    public IRelayCommand<CommitRowViewModel?> RewordCommand { get; }

    public IRelayCommand<CommitRowViewModel?> SquashCommand { get; }

    public IRelayCommand<CommitRowViewModel?> DropCommand { get; }

    public IRelayCommand<CommitRowViewModel?> EditFromHereCommand { get; }

    /// <summary>Why <paramref name="row"/> can't get <paramref name="action"/> (null: just open the editor at it), or null when it can.</summary>
    public string? Reason(CommitRowViewModel? row, RebaseAction? action)
    {
        if (_edit.Hint is { } hint)
        {
            return hint;
        }

        if (row is null)
        {
            return "Select a commit first";
        }

        var summary = row.Summary;
        if (summary.IsMerge || summary.IsRoot || !EditableIds().Contains(summary.Id))
        {
            return summary.IsMerge ? "Merge commits can't be edited here"
                : summary.IsRoot ? "The first commit can't be rewritten"
                : "Only this branch's commits since its newest merge can be edited";
        }

        return action == RebaseAction.Squash && !EditableIds().Contains(summary.ParentIds[0])
            ? "There is no editable commit before it to squash into"
            : null;
    }

    /// <summary>The row's "Edit commits from here…" tooltip: the reason it is unavailable, or what it does.</summary>
    public string Tooltip(CommitRowViewModel? row) => Reason(row, null) ?? "Edit commits from here…: open the plan editor with this commit in it";

    /// <summary>
    /// The commits on HEAD's first-parent line (History's first row) before the newest merge or the root, up to the cap.
    /// Only those loaded so far count; History loads 200 at a time, the same as the cap.
    /// </summary>
    private HashSet<string> EditableIds()
    {
        var byId = _history.Commits.ToDictionary(row => row.Summary.Id, row => row.Summary);
        var editable = new HashSet<string>(StringComparer.Ordinal);
        var current = _history.Commits.FirstOrDefault()?.Summary;
        while (current is { IsMerge: false, IsRoot: false } && editable.Count < RebaseRangeRules.Cap && editable.Add(current.Id))
        {
            current = byId.GetValueOrDefault(current.ParentIds[0]);
        }

        return editable;
    }

    private IRelayCommand<CommitRowViewModel?> Command(RebaseAction? action)
    {
        var command = new RelayCommand<CommitRowViewModel?>(
            row => _edit.ShowCommand.Execute(new RebasePlanPreset((row ?? _history.SelectedCommit)!.Summary.Id, action)),
            row => Reason(row ?? _history.SelectedCommit, action) is null);
        _commands.Add(command);
        return command;
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HistoryViewModel.SelectedCommit) or nameof(RebasePlanViewModel.Hint))
        {
            Refresh();
        }
    }

    private void OnCommitsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Refresh();

    private void Refresh() => _commands.ForEach(command => command.NotifyCanExecuteChanged());
}
