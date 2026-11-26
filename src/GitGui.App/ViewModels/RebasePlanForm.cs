using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Application.Rebase;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>What the plan editor knows when it opens: the branch, the working tree, the installed Git and the clock.</summary>
public sealed record RebasePlanContext(string Branch, bool IsDirty, bool CanUpdateRefs, string? Refusal, DateTimeOffset Now);

/// <summary>Where the editor opens: the range reaches <paramref name="CommitId"/>, whose row gets <paramref name="Action"/>.</summary>
public sealed record RebasePlanPreset(string CommitId, RebaseAction? Action);

/// <summary>
/// Body of the plan editor: the Start after picker, the plan's rows with
/// their actions, reorder and keys, the selected row's files and message, the preview, and the autostash choice.
/// </summary>
public sealed partial class RebasePlanForm : ObservableObject
{
    private readonly IInteractiveRebaseWorkflow _workflow;
    private readonly Action<Exception> _report;
    private RebaseRangeCommit? _start;
    private RebasePlanPreset? _preset;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Command))]
    private bool _autoStash = true;

    public RebasePlanForm(RebasePlanContext context, IInteractiveRebaseWorkflow workflow, Action<Exception> report, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        Context = context;
        _workflow = workflow;
        _report = report;
        Check = new RebasePlanCheck(workflow.PreviewAsync, report, delay);
        Selection = new RebasePlanSelection(Rows, workflow.FilesAsync, report);
        Rows.Changed += (_, _) => OnPlanChanged();

        // The message box follows the selected row; the row being worked on is the one whose action just changed.
        Rows.ActionChanged += (_, row) => Selection.Row = row;
        Selection.MessageEdited += (_, _) => OnPropertyChanged(nameof(IsEdited));
        MoveUpCommand = new RelayCommand(() => Move(-1));
        MoveDownCommand = new RelayCommand(() => Move(1));
        SetActionCommand = new RelayCommand<string>(SetAction);
    }

    /// <summary>Raised after a keyboard move, so the view can put focus back on the moved row.</summary>
    public event EventHandler<RebasePlanRowViewModel>? MovedRow;

    public RebasePlanContext Context { get; }

    public RebasePlanRows Rows { get; } = new();

    public RebasePlanCheck Check { get; }

    public RebasePlanSelection Selection { get; }

    public RebaseRange? Range { get; private set; }

    public IReadOnlyList<RebaseRangeCommit> Starts => Range?.Starts ?? [];

    /// <summary>The Start after picker; choosing another commit reads the range again, keeping the rows' actions.</summary>
    public RebaseRangeCommit? Start
    {
        get => _start;
        set
        {
            if (value is not null && value.Id != _start?.Id)
            {
                _ = LoadAsync(value.Id, null);
            }
        }
    }

    public string? StartNote => Range?.DefaultReason;

    public string? LimitNote => RebasePlanText.Limit(Range);

    public bool IsLoading { get; private set; }

    /// <summary>Opened by Reword…: the cursor goes to the message, not the list.</summary>
    public bool FocusesMessage => _preset?.Action == RebaseAction.Reword;

    public IRelayCommand MoveUpCommand { get; }

    public IRelayCommand MoveDownCommand { get; }

    /// <summary>Parameter: a key ("P", "R", "S", "F", "E", "D") or an action name.</summary>
    public IRelayCommand<string> SetActionCommand { get; }

    public bool ShowsAutostash => Context.IsDirty;

    public string Title => RebasePlanText.Title(Context.Branch, Range);

    public RebasePlan? Plan => Range is { } range ? Rows.Plan(range.StartId, range.HeadId) : null;

    public bool IsUnchanged => Plan is not { } plan || RebasePlanRules.IsUnchanged(plan, Range!.OriginalOrder);

    /// <summary>The user changed something Cancel would throw away.</summary>
    public bool IsEdited => !IsUnchanged || Rows.Rows.Any(row => row.MessageEdited);

    /// <summary>Why Apply is unavailable: the repository's state, a read that failed, or a plan Git can't run.</summary>
    public string? Problem { get; private set; }

    public Callout? ProblemCallout => Problem is { } text ? new Callout(CalloutKind.Warn, text) : null;

    public bool CanSubmit => Plan is not null && Problem is null && !IsUnchanged && !IsLoading;

    public bool IsWarning => Check.IsWarning || Problem is not null;

    public string Command => Range is { } range ? RebasePlanText.Command(new RebasePlanRequest(range.StartId, ShowsAutostash && AutoStash, Context.CanUpdateRefs)) : "git rebase -i";

    /// <summary>The plan as Git's todo, for the expandable preview.</summary>
    public string Todo => Plan is { } plan ? RebaseTodo.Write(plan, ".git/gitgui-rebase").Todo.TrimEnd('\n') : string.Empty;

    /// <summary>Reads the range after <paramref name="startId"/> (the default when null); a preset widens it to reach a commit.</summary>
    public async Task LoadAsync(string? startId, RebasePlanPreset? preset)
    {
        (IsLoading, Problem) = (true, Context.Refusal);
        RaiseAll();
        try
        {
            _preset = preset ?? _preset;
            var read = await _workflow.RangeAsync(startId);
            if (read.Value is { } range && preset is not null)
            {
                read = await Widened(range, preset) ?? read;
            }

            Range = read.Value ?? Range;
            _start = Range?.Starts.FirstOrDefault(commit => commit.Id == Range.StartId);
            Problem = Context.Refusal ?? read.Problem;
            Rows.Reset(Range?.Commits.Select(commit => new RebasePlanRowViewModel(commit, Context.Now)) ?? []);
            Select(preset);
        }
        catch (Exception exception)
        {
            _report(exception);
        }
        finally
        {
            IsLoading = false;
            RaiseAll();
        }
    }

    // Starts lists the first-parent line newest first, from HEAD's parent: the start that keeps the commit in range is the
    // entry after it, and one further when it folds into its parent, which must then be in range too. Never narrows.
    private async Task<RebasePlanRead<RebaseRange>?> Widened(RebaseRange range, RebasePlanPreset preset)
    {
        var starts = range.Starts.ToList();
        var at = preset.CommitId == range.HeadId ? -1 : starts.FindIndex(commit => commit.Id == preset.CommitId);
        var needed = at + 1 + (preset.Action is RebaseAction.Squash or RebaseAction.Fixup ? 1 : 0);
        var current = starts.FindIndex(commit => commit.Id == range.StartId);
        return (at >= 0 || preset.CommitId == range.HeadId) && needed > current && needed < starts.Count
            ? await _workflow.RangeAsync(starts[needed].Id)
            : null;
    }

    private void Select(RebasePlanPreset? preset)
    {
        var row = Rows.Rows.FirstOrDefault(candidate => candidate.Commit.Id == preset?.CommitId) ?? Rows.Rows.LastOrDefault();
        if (row is not null && preset?.Action is { } action)
        {
            RebasePlanRows.SetAction(row, action);
        }

        Selection.Row = row;
    }

    private void Move(int delta)
    {
        if (Selection.Row is { } row)
        {
            // The list drops its selection when a row moves; the moved row stays the one being worked on.
            Rows.Move(row, delta);
            Selection.Row = row;
            MovedRow?.Invoke(this, row);
        }
    }

    private void SetAction(string? key)
    {
        var choice = RebaseActionChoice.All.FirstOrDefault(candidate =>
            string.Equals(candidate.Key, key, StringComparison.OrdinalIgnoreCase) || string.Equals(candidate.Label, key, StringComparison.OrdinalIgnoreCase));
        if (Selection.Row is { } row && choice is not null)
        {
            RebasePlanRows.SetAction(row, choice.Action);
        }
    }

    private void OnPlanChanged()
    {
        if (Plan is { } plan)
        {
            Problem = Context.Refusal ?? RebasePlanRules.Problem(plan);
            _ = Check.RequestAsync(plan, Range?.Upstream, IsUnchanged);
        }

        RaiseAll();
    }

    private void RaiseAll()
    {
        foreach (var name in new[] { nameof(Range), nameof(Starts), nameof(Start), nameof(StartNote), nameof(LimitNote), nameof(IsLoading), nameof(Title), nameof(Plan), nameof(IsUnchanged), nameof(IsEdited), nameof(Problem), nameof(ProblemCallout), nameof(CanSubmit), nameof(IsWarning), nameof(Command), nameof(Todo) })
        {
            OnPropertyChanged(name);
        }
    }
}
