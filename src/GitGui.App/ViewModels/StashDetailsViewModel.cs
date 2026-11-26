using GitGui.Application.Stashes;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>A stash file chosen for review; the diff pane loads it through the stash workflow.</summary>
public sealed record StashFileSelection(StashScope Scope, GitStash Stash, GitStashFile File, string Title);

/// <summary>
/// The selected stash for the main pane: its header (message, branch, age, short hash), the files it holds (tracked
/// changes, then the untracked files saved with <c>-u</c>, as added files), and which file is being reviewed. The rows
/// and the diff are the History commit detail's own. Null <see cref="Stash"/> means no stash is selected.
/// </summary>
public sealed class StashDetailsViewModel : ViewModelBase
{
    private readonly IStashWorkflow _workflow;
    private CancellationTokenSource? _loading;
    private StashScope? _scope;
    private GitStash? _stash;
    private IReadOnlyList<GitStashFile> _stashFiles = [];
    private CommitFileRowViewModel[] _files = [];
    private CommitFileRowViewModel? _selectedFile;
    private string? _notice;

    public StashDetailsViewModel(IStashWorkflow workflow, StashActionsViewModel actions)
    {
        _workflow = workflow;
        Actions = actions;
    }

    /// <summary>Raised with the file to diff, or null when no file is selected.</summary>
    public event EventHandler<StashFileSelection?>? FileSelected;

    /// <summary>"Apply and keep" and "Drop…" in the header.</summary>
    public StashActionsViewModel Actions { get; }

    public GitStash? Stash
    {
        get => _stash;
        private set
        {
            if (SetField(ref _stash, value))
            {
                foreach (var name in new[] { nameof(HasStash), nameof(Message), nameof(Branch), nameof(Age), nameof(Date), nameof(Hash), nameof(Ref), nameof(IsBackup) })
                {
                    Raise(name);
                }
            }
        }
    }

    public bool HasStash => _stash is not null;

    public string Message => _stash?.Message ?? string.Empty;

    /// <summary>"on main", or empty when the stash names no branch.</summary>
    public string Branch => _stash?.Branch is { } branch ? $"on {branch}" : string.Empty;

    public string Age => _stash is null ? string.Empty : RelativeAge.Long(_stash.Date, DateTimeOffset.Now);

    /// <summary>When it was made, and its place in the list, for the age's tooltip.</summary>
    public string Date => _stash is null ? string.Empty
        : $"{_stash.Ref} · {_stash.Date.LocalDateTime.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)}";

    public string Hash => _stash is null ? string.Empty : _stash.Id[..Math.Min(7, _stash.Id.Length)];

    public string Ref => _stash?.Ref ?? string.Empty;

    public bool IsBackup => _stash?.IsBackup == true;

    public string? Notice
    {
        get => _notice;
        private set => SetField(ref _notice, value);
    }

    public IReadOnlyList<CommitFileRowViewModel> Files => _files;

    public CommitFileRowViewModel? SelectedFile
    {
        get => _selectedFile;
        set
        {
            if (SetField(ref _selectedFile, value))
            {
                FileSelected?.Invoke(this, Current);
            }
        }
    }

    /// <summary>The comparison for the selected file, or null.</summary>
    public StashFileSelection? Current =>
        _selectedFile is { } row && _scope is { } scope && _stash is { } stash && Array.IndexOf(_files, row) is >= 0 and var index
            ? new StashFileSelection(scope, stash, _stashFiles[index], $"{row.Path}  -  {stash.Ref}")
            : null;

    public async Task ShowAsync(StashScope scope, GitStash stash)
    {
        Reset();
        _scope = scope;
        Stash = stash;
        _loading = new CancellationTokenSource();
        var token = _loading.Token;

        var result = await _workflow.LoadDetailsAsync(scope, stash, token);
        if (token.IsCancellationRequested || IsDisposed)
        {
            return;
        }

        if (result.Status == StashReadStatus.Loaded)
        {
            _stashFiles = result.Value!.Files;
            SetFiles(_stashFiles.Select(file => new CommitFileRowViewModel(file.File)).ToArray());
            SelectedFile = _files.FirstOrDefault();
        }
        else if (result.Status == StashReadStatus.Failed)
        {
            Notice = $"Could not load this stash: {result.Message}";
        }
    }

    /// <summary>
    /// After the list was read again: keeps showing the stash at its new <c>stash@{n}</c>, so the header's actions
    /// name the right one, or clears the selection when it is gone (dropped, restored, or another repository).
    /// </summary>
    public void Follow(StashScope? scope, IReadOnlyList<GitStash> stashes)
    {
        if (_stash is not { } shown)
        {
            return;
        }

        var now = scope?.SessionId == _scope?.SessionId ? stashes.FirstOrDefault(stash => stash.Id == shown.Id) : null;
        if (now is null)
        {
            Clear();
        }
        else if (now.Index != shown.Index)
        {
            Stash = now;
        }
    }

    /// <summary>Clears the selection when it belongs to another repository (or none is open).</summary>
    public void LeaveOtherSessions(StashScope? scope)
    {
        if (_stash is not null && scope?.SessionId != _scope?.SessionId)
        {
            Clear();
        }
    }

    public void Clear()
    {
        Reset();
        Stash = null;
    }

    private void SetFiles(CommitFileRowViewModel[] files)
    {
        _files = files;
        Raise(nameof(Files));
    }

    private void Reset()
    {
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;
        _scope = null;
        _stashFiles = [];
        SetFiles([]);
        Notice = null;
        SelectedFile = null;
    }

    protected override void OnDisposed()
    {
        _loading?.Cancel();
        _loading?.Dispose();
    }
}
