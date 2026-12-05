using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.Sessions;
using GitGui.Application.Tags;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>One row of the sidebar's TAGS section.</summary>
public sealed record SidebarTagRow(GitTag Tag)
{
    public string Name => Tag.Name;

    public string ShortId => Tag.ShortId;

    public bool IsAnnotated => Tag.IsAnnotated;

    /// <summary>The list, for the row's menu (a context menu is its own popup and can't reach the sidebar).</summary>
    public TagListViewModel? List { get; init; }

    public string Tooltip =>
        $"{Tag.Name} · {(Tag.IsAnnotated ? "annotated" : "lightweight")} tag on {Tag.ShortId}"
        + (Tag.Date is { } date ? $" · {date.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}" : string.Empty)
        + "\nClick to show the commit in History.";
}

/// <summary>
/// The repository's tags, newest first, for the sidebar's TAGS section: filtered by name, collapsible. Like the stash list it
/// reloads when the repository snapshot changes (every write, Fetch included, moves the snapshot on) and after F5. A stale
/// result is never shown. Clicking a row asks History to select the tag's commit (<see cref="RevealRequested"/>).
/// </summary>
public sealed class TagListViewModel : ViewModelBase
{
    /// <summary>The filter box shows once there are more tags than this.</summary>
    public const int FilterThreshold = 8;

    private readonly ITagWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private CancellationTokenSource? _loading;
    private TagScope? _loadedScope;
    private IReadOnlyList<GitTag> _tags = [];
    private IReadOnlyList<SidebarTagRow> _rows = [];
    private string _filter = string.Empty;
    private string? _note;
    private bool _isActive = true;
    private bool _isExpanded = true;

    public TagListViewModel(ITagWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        Create = new TagCreateViewModel(workflow, sessions, state, overlay, () => _tags.Select(tag => tag.Name).ToArray());
        Create.Created += OnCreated;
        Push = new TagPushViewModel(workflow, sessions, state);
        Delete = new TagDeleteViewModel(workflow, sessions, state, overlay);
        Delete.Deleted += OnDeleted;
        CheckOut = new TagCheckOutViewModel(workflow, sessions, state, overlay);
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        SelectCommand = new RelayCommand<SidebarTagRow?>(row =>
        {
            if (row is not null)
            {
                RevealRequested?.Invoke(this, row.Tag.CommitId);
            }
        });
        ClearFilterCommand = new RelayCommand(() => Filter = string.Empty);
        ToggleExpandedCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
        _sessions.SnapshotChanged += OnSnapshotChanged;
    }

    /// <summary>Create tag… (History, the commit header, the palette and the Repository menu).</summary>
    public TagCreateViewModel Create { get; }

    /// <summary>Push tag (a row) and Push all tags (the header).</summary>
    public TagPushViewModel Push { get; }

    /// <summary>Delete tag… (a row's menu), here and/or on origin.</summary>
    public TagDeleteViewModel Delete { get; }

    /// <summary>Check out… (a row's menu): a branch at the tag, or detached.</summary>
    public TagCheckOutViewModel CheckOut { get; }

    /// <summary>A tag was clicked: the commit id History should select.</summary>
    public event EventHandler<string>? RevealRequested;

    /// <summary>Parameter: a <see cref="SidebarTagRow"/>.</summary>
    public IRelayCommand<SidebarTagRow?> SelectCommand { get; }

    public IRelayCommand ClearFilterCommand { get; }

    /// <summary>The section header's chevron: folds or unfolds the rows.</summary>
    public IRelayCommand ToggleExpandedCommand { get; }

    public string ToggleTooltip => _isExpanded ? "Hide the tags" : "Show the tags";

    /// <summary>Every tag read, newest first.</summary>
    public IReadOnlyList<GitTag> Tags => _tags;

    /// <summary>The tags the filter lets through.</summary>
    public IReadOnlyList<SidebarTagRow> Rows
    {
        get => _rows;
        private set => SetField(ref _rows, value);
    }

    public int Count => _tags.Count;

    /// <summary>Shows only tags whose name contains this text (any case).</summary>
    public string Filter
    {
        get => _filter;
        set
        {
            if (SetField(ref _filter, value ?? string.Empty))
            {
                Show();
            }
        }
    }

    public bool ShowsFilter => _tags.Count > FilterThreshold;

    /// <summary>The section's rows are shown (its header toggles it).</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetField(ref _isExpanded, value))
            {
                Raise(nameof(ToggleTooltip));
            }
        }
    }

    /// <summary>"No tags", "No tags match", or why the list could not be read; null while there is nothing to say.</summary>
    public string? Note
    {
        get => _note;
        private set
        {
            SetField(ref _note, value);
            Raise(nameof(HasNote));
        }
    }

    public bool HasNote => _note is not null;

    /// <summary>Loads only while shown (the sidebar is visible); showing it again catches up.</summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (SetField(ref _isActive, value) && value)
            {
                Start(EnsureLoadedAsync);
            }
        }
    }

    /// <summary>Reads the list again even if the snapshot did not change (F5, or a tag changed by this app).</summary>
    public void Reload()
    {
        _loadedScope = null;
        Start(EnsureLoadedAsync);
    }

    public async Task EnsureLoadedAsync()
    {
        var scope = _workflow.CurrentScope;
        if (scope is null)
        {
            _loadedScope = null;
            Fill([], null);
            return;
        }

        if (scope == _loadedScope || !_isActive)
        {
            return;
        }

        _loading?.Cancel();
        _loading?.Dispose();
        var source = _loading = new CancellationTokenSource();
        var result = await _workflow.LoadAsync(scope, source.Token);
        if (source.IsCancellationRequested || IsDisposed)
        {
            return;
        }

        if (result.Status == TagReadStatus.Loaded)
        {
            _loadedScope = scope;
            Fill(result.Tags!, null);
        }
        else if (result.Status == TagReadStatus.Failed)
        {
            Fill([], $"Could not read the tags: {result.Message}");
        }
    }

    private void Fill(IReadOnlyList<GitTag> tags, string? failure)
    {
        _tags = tags;
        Raise(nameof(Tags));
        Raise(nameof(Count));
        Raise(nameof(ShowsFilter));
        Show(failure);
    }

    private void Show(string? failure = null)
    {
        Rows = _tags.Where(tag => tag.Name.Contains(_filter.Trim(), StringComparison.OrdinalIgnoreCase)).Select(tag => new SidebarTagRow(tag) { List = this }).ToArray();
        Note = failure
            ?? (_sessions.Current is null ? null
                : _tags.Count == 0 ? "No tags"
                : Rows.Count == 0 ? "No tags match"
                : null);
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => RunOnUiContext(() => Start(EnsureLoadedAsync));

    private void OnDeleted(object? sender, EventArgs e) => RunOnUiContext(Reload);

    // A created tag shows at once; a push the dialog asked for runs after. A failed push keeps the tag here and says so.
    private void OnCreated(object? sender, TagCreated created) =>
        RunOnUiContext(() =>
        {
            Reload();
            if (created.Push)
            {
                Start(async () =>
                {
                    if (await Push.PushAsync(created.Name) is { IsSuccess: false } failed)
                    {
                        _state.Show(failed with { Message = $"Created {created.Name} here, but pushing it failed: {failed.Message}" });
                    }
                });
            }
        });

    private void Start(Func<Task> work) => Background.Run(work, _state.Report);

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        Create.Created -= OnCreated;
        Create.Dispose();
        Push.Dispose();
        Delete.Deleted -= OnDeleted;
        Delete.Dispose();
        CheckOut.Dispose();
        _loading?.Cancel();
        _loading?.Dispose();
    }
}
