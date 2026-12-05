using System.ComponentModel;
using GitGui.App.Syntax;
using GitGui.Application.Compare;
using GitGui.Application.Diff;
using GitGui.Application.FileHistory;
using GitGui.Application.History;
using GitGui.Application.Stashes;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>Read-only diff for the selected comparison, unified or split. Only the latest selection may publish.</summary>
public sealed class DiffViewModel : ViewModelBase
{
    private const string NothingSelected = "Select a file to review its changes.";

    private readonly IRepositoryDiffWorkflow _workflow;
    private readonly IHistoryWorkflow _history;
    private readonly IStashWorkflow _stashes;
    private readonly ICompareWorkflow _compare;
    private readonly IFileHistoryWorkflow _files;
    private CancellationTokenSource? _loading;
    private object? _current;
    private DiffDocument _document = DiffDocument.Empty;
    private IReadOnlyList<object>? _split;
    private DiffHeaderViewModel? _header;
    private string _title = NothingSelected;
    private string? _notice;
    private bool _isLoading;
    private Action? _reload;
    private DiffHunkRow? _scrollTarget;

    public DiffViewModel(DiffSources sources, DiffLayoutViewModel layout, HunkActionsViewModel hunks, DiffWhitespaceViewModel whitespace)
    {
        _workflow = sources.Changes;
        _history = sources.History;
        _stashes = sources.Stashes;
        _compare = sources.Compare;
        _files = sources.Files;
        Layout = layout;
        Hunks = hunks;
        Whitespace = whitespace;
        Layout.PropertyChanged += OnLayoutChanged;
        Hunks.ReloadRequested += OnReloadRequested;
        Whitespace.Changed += OnReloadRequested;
        Hunks.Whitespace = whitespace;
    }

    /// <summary>Settings → Diffs → Ignore whitespace; changing it reads the shown diff again.</summary>
    public DiffWhitespaceViewModel Whitespace { get; }

    /// <summary>The header's History and Blame buttons open the File tab through this; set by the workspace.</summary>
    public FileHistoryEntry? FileEntry { get; set; }

    /// <summary>Stage hunk / Unstage hunk on the hunk headers.</summary>
    public HunkActionsViewModel Hunks { get; }

    /// <summary>The hunk the view scrolls to after one was applied (the one now in its place).</summary>
    public DiffHunkRow? ScrollTarget
    {
        get => _scrollTarget;
        private set => SetField(ref _scrollTarget, value);
    }

    /// <summary>The shared Unified/Split setting.</summary>
    public DiffLayoutViewModel Layout { get; }

    /// <summary>A plain description of what is shown ("path  -  staged (HEAD to index)"); the header shows it visually.</summary>
    public string Title
    {
        get => _title;
        private set => SetField(ref _title, value);
    }

    public DiffHeaderViewModel? Header
    {
        get => _header;
        private set
        {
            SetField(ref _header, value);
            Hunks.Entry = value?.Entry is { IsConflict: false } entry ? entry : null;
            Raise(nameof(HasSelection));
        }
    }

    /// <summary>False shows the "Select a file" empty state instead of the header and rows.</summary>
    public bool HasSelection => _current is not null;

    /// <summary>The diff's lines in order, without hunk headers.</summary>
    public IReadOnlyList<DiffLineViewModel> Lines => _document.Lines;

    /// <summary>What the list shows: hunk headers plus unified lines, or plus split rows.</summary>
    public IReadOnlyList<object> Rows => Layout.IsSplit ? _split ??= DiffLines.Split(_document.Unified) : _document.Unified;

    public string AddedText => $"+{_document.Added}";

    public string RemovedText => $"−{_document.Removed}";

    public bool HasCounts => _document.Added + _document.Removed > 0;

    public string? Notice
    {
        get => _notice;
        private set => SetField(ref _notice, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetField(ref _isLoading, value);
    }

    /// <summary>Starts loading the selection, cancelling any read still running for a previous one.</summary>
    public void Show(ComparisonSelection? selection) =>
        Begin(selection, selection?.Title, selection?.Entry is { } entry ? DiffHeaderViewModel.For(entry) : null, selection?.Request.Path,
            token => _workflow.LoadAsync(selection!.Request, token));

    /// <summary>Shows a file as it changed in a commit. Same latest-selection-wins rule as <see cref="Show"/>.</summary>
    public void ShowCommitFile(CommitFileSelection? selection) =>
        Begin(selection, selection?.Title, selection is null ? null : DiffHeaderViewModel.For(selection.Request), selection?.Request.File.Path,
            token => LoadCommitFileAsync(selection!.Request, token));

    /// <summary>Shows a file as a stash saved it. Same latest-selection-wins rule as <see cref="Show"/>.</summary>
    public void ShowStashFile(StashFileSelection? selection) =>
        Begin(selection, selection?.Title, selection is null ? null : DiffHeaderViewModel.For(selection), selection?.File.File.Path,
            async token =>
            {
                var result = await _stashes.LoadFileDiffAsync(selection!.Scope, selection.File, token);
                return result.Status switch
                {
                    StashReadStatus.Loaded => new DiffResult(DiffStatus.Loaded, result.Value),
                    StashReadStatus.Obsolete => new DiffResult(DiffStatus.Obsolete),
                    _ => new DiffResult(DiffStatus.Failed, Message: result.Message, Details: result.Details)
                };
            });

    /// <summary>Shows a file as it differs between two compare sides. Same latest-selection-wins rule as <see cref="Show"/>.</summary>
    public void ShowCompareFile(CompareFileSelection? selection) =>
        Begin(selection, selection?.Title, selection is null ? null : DiffHeaderViewModel.For(selection), selection?.Request.File.Path,
            token => _compare.LoadFileDiffAsync(selection!.Request, token));

    /// <summary>Shows a File tab row: the commit's change to the file, or its uncommitted change. Latest selection wins.</summary>
    public void ShowFileRevision(FileRevisionSelection? selection) =>
        Begin(selection, selection?.Title, selection is null ? null : DiffHeaderViewModel.For(selection), selection?.Path,
            async token => Result(await _files.LoadDiffAsync(new FileDiffRequest(selection!.Scope, selection.Row.Revision, selection.Path), token)));

    private void Begin(object? key, string? title, DiffHeaderViewModel? header, string? path, Func<CancellationToken, Task<DiffResult>> load)
    {
        _loading?.Cancel();
        _loading?.Dispose();
        _loading = null;
        _reload = () => Begin(key, title, header, path, load);
        _current = IsDisposed ? null : key;
        Header = _current is null ? null : header;
        SetDocument(DiffDocument.Empty);
        Notice = null;
        Title = title ?? NothingSelected;

        if (_current is null)
        {
            IsLoading = false;
            return;
        }

        _loading = new CancellationTokenSource();
        _ = LoadAsync(key!, load, SyntaxLanguages.FromPath(path), _loading.Token);
    }

    private async Task<DiffResult> LoadCommitFileAsync(CommitFileRequest request, CancellationToken token) =>
        Result(await _history.LoadFileDiffAsync(request, token));

    private static DiffResult Result(HistoryResult<GitDiffContent> result) => result.Status switch
    {
        HistoryStatus.Loaded => new DiffResult(DiffStatus.Loaded, result.Value),
        HistoryStatus.Obsolete => new DiffResult(DiffStatus.Obsolete),
        _ => new DiffResult(DiffStatus.Failed, Message: result.Message, Details: result.Details)
    };

    private async Task LoadAsync(object key, Func<CancellationToken, Task<DiffResult>> load, SyntaxLanguage language, CancellationToken token)
    {
        IsLoading = true;
        DiffResult result;
        DiffDocument? document = null;
        try
        {
            result = await load(token);

            // Parsing and colouring run off the UI thread, so a large diff never freezes the window.
            if (result is { Status: DiffStatus.Loaded, Content: { Kind: GitDiffKind.Text } content })
            {
                document = await Task.Run(() => DiffLines.Parse(content.Text, language), token);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception)
        {
            result = new DiffResult(DiffStatus.Failed, Message: exception.Message);
        }

        // A later selection (or disposal) owns the display now; drop this result.
        if (token.IsCancellationRequested || IsDisposed || !ReferenceEquals(_current, key))
        {
            return;
        }

        Apply(result, document);
        IsLoading = false;
    }

    private void Apply(DiffResult result, DiffDocument? document)
    {
        switch (result.Status)
        {
            case DiffStatus.Loaded when document is not null:
                SetDocument(document);
                ScrollTarget = Hunks.TakeScrollTarget(document.Unified);
                Notice = DiffNotice.For(_document, Whitespace.IgnoreWhitespace, Hunks.IsOffWhileIgnoringWhitespace);
                break;
            case DiffStatus.Loaded:
                Notice = result.Content?.Notice;
                break;
            case DiffStatus.Obsolete:
                Notice = "The changes were updated. Reselect the file to see the current diff.";
                break;
            default:
                Notice = $"Could not load the diff: {result.Message}";
                break;
        }
    }

    private void SetDocument(DiffDocument document)
    {
        _document = document;
        _split = null;
        Hunks.Rows = document.Unified;
        foreach (var name in new[] { nameof(Lines), nameof(Rows), nameof(AddedText), nameof(RemovedText), nameof(HasCounts) })
        {
            Raise(name);
        }
    }

    private void OnLayoutChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiffLayoutViewModel.Layout))
        {
            Raise(nameof(Rows));
        }
    }

    private void OnReloadRequested(object? sender, EventArgs e) => _reload?.Invoke();

    protected override void OnDisposed()
    {
        Layout.PropertyChanged -= OnLayoutChanged;
        Hunks.ReloadRequested -= OnReloadRequested;
        Whitespace.Changed -= OnReloadRequested;
        Hunks.Dispose();
        Whitespace.Dispose();
        _loading?.Cancel();
        _loading?.Dispose();
        Layout.Dispose();
    }
}

/// <summary>The workflows the diff pane reads from: Changes, History, stashes, Compare and the File tab.</summary>
public sealed record DiffSources(IRepositoryDiffWorkflow Changes, IHistoryWorkflow History, IStashWorkflow Stashes, ICompareWorkflow Compare, IFileHistoryWorkflow Files);
