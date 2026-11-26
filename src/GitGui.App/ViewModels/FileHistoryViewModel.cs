using GitGui.Application.History;

namespace GitGui.App.ViewModels;

/// <summary>
/// The File tab's middle pane: the commits that changed one file, newest first, with the Uncommitted
/// row on top when the list starts at HEAD, and the header (path, start, count). <see cref="Reader"/> does the reads; the
/// selected row drives the main pane while the tab is shown.
/// </summary>
public sealed class FileHistoryViewModel : ViewModelBase
{
    private HistoryScope? _scope;
    private IReadOnlyList<FileRevisionRowViewModel> _rows = [];
    private FileRevisionRowViewModel? _selected;
    private FileRevisionRowViewModel? _outside;
    private bool _hasMore;
    private bool _isActive;
    private string? _failure;

    public FileHistoryViewModel(FileHistoryReader reader)
    {
        Reader = reader;
        Reader.Loaded += OnLoaded;
        Reader.Closed += OnClosed;
        OpenCommitCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() =>
        {
            if (Shown?.Revision is { } revision)
            {
                RequestReveal(revision.Commit.Id);
            }
        });
    }

    /// <summary>Raised when the main pane should switch source: a row was chosen, or the tab was shown or hidden.</summary>
    public event EventHandler<FileRevisionSelection?>? DiffSourceChanged;

    /// <summary>Raised with a commit id to show in History.</summary>
    public event EventHandler<string>? RevealRequested;

    /// <summary>The header's "Open commit": the shown commit in History.</summary>
    public CommunityToolkit.Mvvm.Input.IRelayCommand OpenCommitCommand { get; }

    /// <summary>Reads, Load more and Cancel.</summary>
    public FileHistoryReader Reader { get; }

    /// <summary>The open file and where its list starts, or null when the tab is closed.</summary>
    public FileHistoryRequest? Request => Reader.Request;

    public bool IsOpen => Reader.Request is not null;

    /// <summary>The tab's text, the path as folder and name, where the list starts and how many commits it shows.</summary>
    public FileHistoryHeader Header => FileHistoryHeader.For(Reader.Request, Reader.Branch, _scope is null ? null : _rows.Count(row => !row.IsUncommitted), _hasMore);

    public IReadOnlyList<FileRevisionRowViewModel> Rows => _rows;

    public bool HasMore => _hasMore;

    /// <summary>An empty state or failure shown instead of the list, or null.</summary>
    public string? Message => _failure ?? (_scope is not null && _rows.Count == 0 ? FileHistoryText.NoCommits : null);

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (SetField(ref _isActive, value))
            {
                DiffSourceChanged?.Invoke(this, value ? Current : null);
            }
        }
    }

    public FileRevisionRowViewModel? SelectedRow
    {
        get => _selected;
        set
        {
            var wasOutside = _outside is not null;
            _outside = null;
            if (SetField(ref _selected, value) | wasOutside)
            {
                Raise(nameof(Shown));
                ShowSource();
            }
        }
    }

    /// <summary>The row the main pane shows: the selected row, or a commit blame pointed at that the list does not have.</summary>
    public FileRevisionRowViewModel? Shown => _outside ?? _selected;

    /// <summary>The shown row as the main pane reads it, or null.</summary>
    public FileRevisionSelection? Current =>
        Shown is { } row && _scope is { } scope ? new FileRevisionSelection(scope, row, FileHistoryText.Title(row)) : null;

    /// <summary>
    /// Shows <paramref name="commitId"/>: selects its row, or when the list does not have it (Git's --follow missed it, or it
    /// is beyond the loaded rows) shows <paramref name="fallback"/> in the main pane while the list keeps its selection.
    /// </summary>
    public void ShowCommit(string commitId, FileRevisionRowViewModel fallback)
    {
        if (FileRevisionRows.Find(_rows, commitId) is { } row)
        {
            SelectedRow = row;
            return;
        }

        _outside = fallback;
        Raise(nameof(Shown));
        ShowSource();
    }

    /// <summary>Asks for <paramref name="commitId"/> in History ("Open in History", "Open commit").</summary>
    public void RequestReveal(string commitId) => RevealRequested?.Invoke(this, commitId);

    private void ShowSource()
    {
        if (_isActive)
        {
            DiffSourceChanged?.Invoke(this, Current);
        }
    }

    /// <summary>Shows <paramref name="request"/>'s file, replacing any other, and reads its history.</summary>
    public void Open(FileHistoryRequest request)
    {
        Show(null, [], false, null);
        Reader.Open(request);
        Raise(nameof(Request));
        Raise(nameof(IsOpen));
        Raise(nameof(Header));
    }

    /// <summary>Closes the file: the tab disappears and nothing is read until another file is opened.</summary>
    public void Close()
    {
        Reader.Close();
        Show(null, [], false, null);
        Raise(nameof(Request));
        Raise(nameof(IsOpen));
    }

    private void OnLoaded(object? sender, FileHistoryLoaded loaded)
    {
        if (loaded.Result is { Status: HistoryStatus.Loaded, Value: { } read })
        {
            Show(loaded.Scope, FileRevisionRows.From(read, loaded.Request.Path, DateTimeOffset.Now), read.Page.HasMore, null);
        }
        else
        {
            Show(_scope, _rows, _hasMore, FileHistoryText.Failed(loaded.Result.Message));
        }
    }

    private void OnClosed(object? sender, EventArgs e) => Close();

    // Keeps the selected commit (or the Uncommitted row) when it is still listed, else selects the first row.
    private void Show(HistoryScope? scope, IReadOnlyList<FileRevisionRowViewModel> rows, bool hasMore, string? failure)
    {
        var keep = _selected;
        _scope = scope;
        _rows = rows;
        _hasMore = hasMore;
        _failure = failure;
        Reader.SetHasMore(hasMore);
        foreach (var name in new[] { nameof(Rows), nameof(HasMore), nameof(Message), nameof(Header) })
        {
            Raise(name);
        }

        _selected = null;
        SelectedRow = FileRevisionRows.Keep(rows, keep);
        if (_selected is null && _isActive)
        {
            DiffSourceChanged?.Invoke(this, null);
        }
    }

    protected override void OnDisposed()
    {
        Reader.Loaded -= OnLoaded;
        Reader.Closed -= OnClosed;
        Reader.Dispose();
    }
}
