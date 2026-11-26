using GitGui.Application.History;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The selected commit's header (subject, message, author, age, hash, refs) and changed files, and which of those
/// files is being reviewed. A newly shown commit selects its first file.
/// </summary>
public sealed class CommitDetailsViewModel : ViewModelBase
{
    private const int FileCap = 500;

    private readonly IHistoryWorkflow _workflow;
    private CancellationTokenSource? _loading;
    private HistoryScope? _scope;
    private GitCommitSummary? _commit;
    private IReadOnlyList<CommitFileRowViewModel> _files = [];
    private CommitFileRowViewModel? _selectedFile;
    private string _body = string.Empty;
    private string? _notice;

    public CommitDetailsViewModel(IHistoryWorkflow workflow)
    {
        _workflow = workflow;
    }

    /// <summary>Raised with the file to diff, or null when no file is selected.</summary>
    public event EventHandler<CommitFileSelection?>? FileSelected;

    public bool HasCommit => _commit is not null;

    public string Subject => _commit?.Subject ?? string.Empty;

    public string Author => _commit?.AuthorName ?? string.Empty;

    /// <summary>"2 hours ago" or "just now".</summary>
    public string Age => _commit is null ? string.Empty : RelativeAge.Long(_commit.AuthorDate, DateTimeOffset.Now);

    public string Hash => _commit is null ? string.Empty : _commit.Id[..Math.Min(7, _commit.Id.Length)];

    /// <summary>The author date in full, for the age's tooltip.</summary>
    public string Date => _commit?.AuthorDate.LocalDateTime.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

    public IReadOnlyList<RefPillViewModel> Refs => _commit is null ? [] : RefPillViewModel.For(_commit);

    /// <summary>The message after the subject line; empty when the commit has none.</summary>
    public string Body
    {
        get => _body;
        private set
        {
            SetField(ref _body, value);
            Raise(nameof(HasBody));
        }
    }

    public bool HasBody => _body.Length > 0;

    public string? Notice
    {
        get => _notice;
        private set => SetField(ref _notice, value);
    }

    public IReadOnlyList<CommitFileRowViewModel> Files
    {
        get => _files;
        private set => SetField(ref _files, value);
    }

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
    public CommitFileSelection? Current =>
        _selectedFile is { } row && _scope is { } scope && _commit is { } commit
            ? new CommitFileSelection(new CommitFileRequest(scope, commit.Id, row.File), $"{row.Path}  -  commit {commit.ShortId}")
            : null;

    public async Task ShowAsync(HistoryScope scope, GitCommitSummary commit)
    {
        Reset();
        _scope = scope;
        SetCommit(commit);
        var token = BeginLoad();

        var result = await _workflow.LoadDetailsAsync(new CommitDetailsRequest(scope, commit.Id), token);
        if (token.IsCancellationRequested || IsDisposed)
        {
            return;
        }

        switch (result.Status)
        {
            case HistoryStatus.Loaded:
                Apply(result.Value!);
                break;
            case HistoryStatus.Failed:
                Notice = $"Could not load this commit: {result.Message}";
                break;
        }
    }

    public void Clear()
    {
        Reset();
        SetCommit(null);
    }

    private void Apply(GitCommitDetails details)
    {
        Body = MessageBody(details.Body, details.Summary.Subject);
        Files = details.Files.Select(file => new CommitFileRowViewModel(file)).ToArray();
        Notice = details.Summary.IsMerge
            ? "Merge commit: files are compared with the first parent."
            : details.Files.Count >= FileCap ? $"Showing the first {FileCap} files." : null;
        SelectedFile = Files.FirstOrDefault();
    }

    // Git returns the whole message; the subject is already shown, so keep only what follows it.
    private static string MessageBody(string message, string subject)
    {
        var text = message.Trim();
        return text.StartsWith(subject, StringComparison.Ordinal) ? text[subject.Length..].Trim() : text;
    }

    private void SetCommit(GitCommitSummary? commit)
    {
        _commit = commit;
        foreach (var name in new[] { nameof(HasCommit), nameof(Subject), nameof(Author), nameof(Age), nameof(Hash), nameof(Date), nameof(Refs) })
        {
            Raise(name);
        }
    }

    private CancellationToken BeginLoad()
    {
        _loading = new CancellationTokenSource();
        return _loading.Token;
    }

    private void Reset()
    {
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;
        _scope = null;
        Files = [];
        Body = string.Empty;
        Notice = null;
        SelectedFile = null;
    }

    protected override void OnDisposed()
    {
        _loading?.Cancel();
        _loading?.Dispose();
    }
}
