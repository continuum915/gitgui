using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.Application.Rebase;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>A file the selected commit changed, as the plan editor lists it ("M src/a.cs +3 −1").</summary>
public sealed record RebasePlanFileRow(string Status, string Path, string Counts);

/// <summary>
/// The plan editor's selected row: its files (read on selection, so commits can be told apart) and the message editor,
/// which edits the message of the group the row belongs to: a reword, or a squash group's combined message.
/// </summary>
public sealed class RebasePlanSelection : ObservableObject
{
    private readonly RebasePlanRows _rows;
    private readonly Func<string, CancellationToken, Task<RebasePlanRead<IReadOnlyList<GitCommitFile>>>> _files;
    private readonly Action<Exception> _report;
    private CancellationTokenSource? _loading;
    private RebasePlanRowViewModel? _row;

    public RebasePlanSelection(RebasePlanRows rows, Func<string, CancellationToken, Task<RebasePlanRead<IReadOnlyList<GitCommitFile>>>> files, Action<Exception> report)
    {
        _rows = rows;
        _files = files;
        _report = report;
        rows.Changed += (_, _) => RaiseEditor();
    }

    /// <summary>Raised when the user edits a message (the plan's todo changes, its trees don't).</summary>
    public event EventHandler? MessageEdited;

    public RebasePlanRowViewModel? Row
    {
        get => _row;
        set
        {
            if (ReferenceEquals(value, _row))
            {
                return;
            }

            if (_row is not null)
            {
                _row.IsSelected = false;
            }

            _row = value;
            if (value is not null)
            {
                value.IsSelected = true;
            }

            OnPropertyChanged();
            RaiseEditor();
            _ = LoadFilesAsync(value);
        }
    }

    public IReadOnlyList<RebasePlanFileRow> Files { get; private set; } = [];

    private RebasePlanRowViewModel? Head => _row is null || !_rows.Rows.Contains(_row) ? null : _rows.Head(_row);

    public bool IsEditable => Head is { IsDropped: false } head && _rows.NeedsMessage(head);

    public string EditorLabel => Head is { } head ? RebasePlanText.EditorLabel(head, IsEditable, _rows.Folded(head).Count) : "Select a commit";

    /// <summary>The group's message; typing into it marks it edited, so later changes to the group don't prefill over it.</summary>
    public string EditorText
    {
        get => Head is { } head ? (IsEditable ? head.Message : head.Commit.Message) : string.Empty;
        set
        {
            if (Head is not { } head || !IsEditable || value == head.Message)
            {
                return;
            }

            (head.Message, head.MessageEdited) = (value, true);
            OnPropertyChanged();
            MessageEdited?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task LoadFilesAsync(RebasePlanRowViewModel? row)
    {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        Files = [];
        OnPropertyChanged(nameof(Files));
        if (row is null)
        {
            return;
        }

        try
        {
            var read = await _files(row.Commit.Id, loading.Token);
            if (!loading.IsCancellationRequested)
            {
                Files = (read.Value ?? []).Select(file => new RebasePlanFileRow(Letter(file.State), file.Path, file.Added is null ? "binary" : $"+{file.Added} −{file.Deleted}")).ToList();
                OnPropertyChanged(nameof(Files));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            _report(exception);
        }
    }

    private static string Letter(GitFileState state) => state.ToString()[..1];

    private void RaiseEditor()
    {
        OnPropertyChanged(nameof(IsEditable));
        OnPropertyChanged(nameof(EditorLabel));
        OnPropertyChanged(nameof(EditorText));
    }
}
