using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.FileHistory;
using GitGui.Application.History;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The File tab's Blame view: blames the shown row's revision (the Uncommitted row = the working
/// file) while the main pane is on Blame, with Ignore whitespace, Blame the parent and its back trail. Commit blames are
/// cached (<see cref="BlameCache"/>); the working file is read again with the list and says when. Limits are shown here,
/// never as a toast. The latest read wins.
/// </summary>
public sealed class BlameViewModel : ViewModelBase
{
    private readonly FileHistoryViewModel _file;
    private readonly OperationStateViewModel _state;
    private readonly BlameCache _cache = new();
    private readonly BlameTrail _trail = new();
    private CancellationTokenSource? _loading;
    private FileRevisionSelection? _selection;
    private IReadOnlyList<BlameRowViewModel> _rows = [];
    private string? _message;
    private string? _details;
    private string _readAt = string.Empty;
    private bool _isLoading;

    public BlameViewModel(FileHistoryViewModel file, FileViewOptionsViewModel options, OperationStateViewModel state)
    {
        _file = file;
        _state = state;
        Options = options;
        Actions = new BlameActions(file, options, this);
        BackCommand = new RelayCommand(Back, () => _trail.CanGoBack);
        _file.DiffSourceChanged += OnSourceChanged;
        Options.PropertyChanged += OnOptionsChanged;
    }

    /// <summary>The Diff | Blame toggle and Ignore whitespace.</summary>
    public FileViewOptionsViewModel Options { get; }

    /// <summary>The run commands: Blame the parent, Show commit changes, Open in History, Copy commit hash, the hash click.</summary>
    public BlameActions Actions { get; }

    public IRelayCommand BackCommand { get; }

    public IReadOnlyList<BlameRowViewModel> Rows => _rows;

    /// <summary>A limit or failure shown instead of the lines ("Blame isn't shown for binary files."), or null.</summary>
    public string? Message => _message;

    /// <summary>Git's output when it refused to blame.</summary>
    public string? Details => _details;

    public bool HasDetails => _details is not null;

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetField(ref _isLoading, value);
    }

    /// <summary>"Read at 14:02" for the working file; empty for a commit.</summary>
    public string ReadAt
    {
        get => _readAt;
        private set => SetField(ref _readAt, value);
    }

    /// <summary>What is blamed: "a1b2c3d" or "the working file".</summary>
    public string Revision => _trail.Current is { } target ? BlameText.Revision(target.CommitId) : string.Empty;

    /// <summary>"a1b2c3d › 9f8e7d6^" after Blame the parent; empty otherwise.</summary>
    public string Breadcrumb => _trail.Breadcrumb;

    public bool CanGoBack => _trail.CanGoBack;

    /// <summary>The line the view scrolls to after Blame the parent (the run's line in the parent).</summary>
    public BlameRowViewModel? ScrollTarget { get; private set; }

    /// <summary>Blames the file as it was just before <paramref name="commit"/>, scrolled to <paramref name="line"/>.</summary>
    public void BlameParent(BlameCommit commit, int line)
    {
        if (commit is { PreviousId: { } id, PreviousPath: { } path })
        {
            _trail.Push(new BlameTarget(id, path, $"{BlameText.Revision(commit.Id)}^", line));
            Start();
        }
    }

    /// <summary>Lights up every line of <paramref name="commitId"/> (null clears), for the gutter's hover.</summary>
    public void Highlight(string? commitId)
    {
        foreach (var row in _rows)
        {
            row.IsHighlighted = row.Commit.Id == commitId;
        }
    }

    private void Back()
    {
        _trail.Back();
        Start();
    }

    private void Start() => Background.Run(LoadAsync, _state.Report);

    private async Task LoadAsync()
    {
        _loading?.Cancel();
        _loading?.Dispose();
        var source = _loading = new CancellationTokenSource();
        if (_selection is not { } selection || _trail.Current is not { } target || !Options.IsBlame)
        {
            // A read this one replaced no longer clears the flag (it is not the latest), so clear it here.
            IsLoading = false;
            Show([], null, null, target: null);
            return;
        }

        IsLoading = true;
        try
        {
            var whitespace = Options.IgnoreWhitespace;
            var result = target.CommitId is { } commit && _cache.Find(commit, target.Path, whitespace) is { } cached
                ? new HistoryResult<BlameFile>(HistoryStatus.Loaded, cached)
                : await _file.Reader.Workflow.LoadBlameAsync(new FileBlameRequest(selection.Scope, target.CommitId, target.Path, whitespace), source.Token);
            var rows = result.Value is { Kind: BlameFileKind.Text } file ? await Task.Run(() => BlameRows.Build(file, target.Path, DateTimeOffset.Now, Actions), source.Token) : [];
            if (!source.IsCancellationRequested && !IsDisposed)
            {
                Remember(target, whitespace, result);
                Apply(target, result, rows);
            }
        }
        finally
        {
            if (ReferenceEquals(_loading, source))
            {
                IsLoading = false;
            }
        }
    }

    private void Remember(BlameTarget target, bool whitespace, HistoryResult<BlameFile> result)
    {
        if (target.CommitId is { } commit && result is { Status: HistoryStatus.Loaded, Value: { } file })
        {
            _cache.Add(commit, target.Path, whitespace, file);
        }
    }

    private void Apply(BlameTarget target, HistoryResult<BlameFile> result, IReadOnlyList<BlameRowViewModel> rows)
    {
        switch (result.Status)
        {
            case HistoryStatus.Loaded:
                var message = result.Value!.Kind == BlameFileKind.Text ? null : BlameText.Message(result.Value, target.Path, target.CommitId);
                Show(rows, message, null, target);
                ReadAt = target.CommitId is null ? $"Read at {DateTime.Now:HH:mm}" : string.Empty;
                break;
            case HistoryStatus.Failed:
                Show([], BlameText.Refused, result.Details ?? result.Message, target);
                break;
        }
    }

    private void Show(IReadOnlyList<BlameRowViewModel> rows, string? message, string? details, BlameTarget? target)
    {
        _rows = rows;
        _message = message;
        _details = details;
        ScrollTarget = target is { Line: > 1 } && rows.Count > 0 ? rows[Math.Min(target.Line, rows.Count) - 1] : null;
        foreach (var name in new[] { nameof(Rows), nameof(Message), nameof(Details), nameof(HasDetails), nameof(Revision), nameof(Breadcrumb), nameof(CanGoBack), nameof(ScrollTarget) })
        {
            Raise(name);
        }

        BackCommand.NotifyCanExecuteChanged();
    }

    // Another row, file or start: a new trail from the shown row's revision.
    private void OnSourceChanged(object? sender, FileRevisionSelection? selection)
    {
        _selection = selection;
        if (selection is null)
        {
            _loading?.Cancel();
            Show([], null, null, null);
            return;
        }

        var commit = selection.Row.Revision?.Commit.Id;
        _trail.Reset(new BlameTarget(commit, selection.Path, commit is null ? "Working file" : BlameText.Revision(commit)));
        Start();
    }

    private void OnOptionsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FileViewOptionsViewModel.View) or nameof(FileViewOptionsViewModel.IgnoreWhitespace))
        {
            Start();
        }
    }

    protected override void OnDisposed()
    {
        _file.DiffSourceChanged -= OnSourceChanged;
        Options.PropertyChanged -= OnOptionsChanged;
        _loading?.Cancel();
        _loading?.Dispose();
    }
}
