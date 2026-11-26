using GitGui.Application.Changes;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>What a conflicted row in the Changes pane shows beside its name: "1/2" settled regions, and a dot for unsaved work.</summary>
public sealed class ConflictRowState : ViewModelBase
{
    private string _progress = string.Empty;
    private bool _isUnsaved;

    /// <summary>"1/2" (settled regions of all), or empty when unknown or not a text conflict.</summary>
    public string Progress
    {
        get => _progress;
        set
        {
            if (SetField(ref _progress, value))
            {
                Raise(nameof(HasProgress));
            }
        }
    }

    public bool HasProgress => _progress.Length > 0;

    public bool IsUnsaved
    {
        get => _isUnsaved;
        set => SetField(ref _isUnsaved, value);
    }

    /// <summary>The dot's accessible name.</summary>
    public string UnsavedTip => "Unsaved picks in the conflict editor";
}

/// <summary>
/// The Changes pane's per-file conflict progress: each conflicted file is read when the list
/// changes (skipped past <see cref="ReadLimit"/> files), and the file open in the editor reports its live counts.
/// </summary>
public sealed class ConflictRows
{
    /// <summary>More conflicted files than this are not read for their counts.</summary>
    public const int ReadLimit = 50;

    private readonly IConflictEditorWorkflow _workflow;
    private readonly Dictionary<string, ConflictRowState> _rows = new(StringComparer.Ordinal);
    private CancellationTokenSource? _reading;

    public ConflictRows(IConflictEditorWorkflow workflow)
    {
        _workflow = workflow;
    }

    /// <summary>The one state object a path's row binds to; the same instance across list rebuilds.</summary>
    public ConflictRowState For(string path)
    {
        if (!_rows.TryGetValue(path, out var row))
        {
            _rows[path] = row = new ConflictRowState();
        }

        return row;
    }

    /// <summary>Shows a file's counts as the editor (or a read) has them.</summary>
    public void Show(string path, int settled, int total, bool unsaved)
    {
        var row = For(path);
        row.Progress = total > 0 ? $"{settled}/{total}" : string.Empty;
        row.IsUnsaved = unsaved;
    }

    /// <summary>Reads the counts of <paramref name="paths"/> (all but <paramref name="skip"/>, which the editor reports) and forgets others.</summary>
    public async Task ReadAsync(IReadOnlyCollection<string> paths, string? skip, IReadOnlyCollection<string> unsaved)
    {
        _reading?.Cancel();
        var reading = _reading = new CancellationTokenSource();
        foreach (var gone in _rows.Keys.Where(path => !paths.Contains(path)).ToArray())
        {
            _rows.Remove(gone);
        }

        if (paths.Count > ReadLimit)
        {
            return;
        }

        foreach (var path in paths.Where(path => path != skip))
        {
            var file = await _workflow.ReadAsync(path, reading.Token);
            var settled = file?.Working.Saved?.Count(result => result is not null) ?? 0;
            Show(path, settled, file is { Kind: ConflictFileKind.Text, Document: { } document } ? document.RegionCount : 0, unsaved.Contains(path));
        }
    }

    /// <summary>Gives each conflicted row of a rebuilt list its state object.</summary>
    public void Attach(IEnumerable<ChangeEntryViewModel> conflicts)
    {
        foreach (var entry in conflicts)
        {
            entry.ConflictRow = For(entry.Path);
        }
    }

    public void Cancel() => _reading?.Cancel();
}
