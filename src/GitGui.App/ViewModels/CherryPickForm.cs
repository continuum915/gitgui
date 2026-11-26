using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Application.CommitActions;
using GitGui.Application.Merge;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// What the cherry-pick dialog knows when it opens: the branch picked onto ("main", "detached HEAD (a1b2c3d)"), the
/// working tree, whether Git can drop empty picks (2.45) and why the repository's state refuses a pick.
/// </summary>
public sealed record CherryPickContext(string Current, bool IsDirty, bool CanDropEmpty, string? Refusal)
{
    /// <summary>The remembered <c>-x</c> choice (<see cref="Domain.App.AppState.CherryPickSourceLine"/>).</summary>
    public bool SourceLine { get; init; }

    public DateTimeOffset Now { get; init; } = DateTimeOffset.Now;
}

/// <summary>
/// Body of the cherry-pick dialog: a filtered branch list, the chosen branch's commits
/// that HEAD lacks as tick rows (read again whenever the branch changes), the conflict preview of the ticked ones, the
/// <c>-x</c> option, the leftover-list callout and the dirty-tree note.
/// </summary>
public sealed partial class CherryPickForm : ObservableObject
{
    private const int OptionLimit = 10;

    private readonly IReadOnlyList<MergeSourceOption> _all;
    private readonly ICherryPickWorkflow _workflow;
    private readonly Action<Exception> _report;
    private CancellationTokenSource? _loading;

    [ObservableProperty]
    private string _filter = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Command), nameof(Request))]
    private bool _sourceLine;

    public CherryPickForm(CherryPickContext context, IReadOnlyList<MergeSourceOption> branches, ICherryPickWorkflow workflow, Action<Exception> report, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        Context = context;
        _all = branches;
        _workflow = workflow;
        _report = report;
        _sourceLine = context.SourceLine;
        Check = new CherryPickCheck(workflow.PreviewAsync, report, delay);
        Check.PropertyChanged += (_, _) => Notify();
        Rows.Changed += (_, _) => OnTicksChanged();
        ChooseCommand = new RelayCommand<MergeSourceOption>(Choose);
        Options = Filtered();
    }

    public CherryPickContext Context { get; }

    public IReadOnlyList<MergeSourceOption> Options { get; private set; }

    public bool HasNoMatch => Options.Count == 0;

    public MergeSourceOption? Selected { get; private set; }

    public IRelayCommand<MergeSourceOption> ChooseCommand { get; }

    /// <summary>Set by the dialog: runs the pick when the form can submit (Enter in the filter).</summary>
    public IRelayCommand? SubmitCommand { get; set; }

    /// <summary>The chosen branch's commits that HEAD lacks, as read; null until read.</summary>
    public CherryPickPreview? Candidates { get; private set; }

    public bool IsLoading { get; private set; }

    public CherryPickRows Rows { get; } = new();

    public CherryPickCheck Check { get; }

    public string Title => $"Cherry-pick onto {Context.Current}";

    public string? ListTitle => Selected is { } source ? $"Commits on {source.Name} that {Context.Current} doesn't have, newest first" : null;

    /// <summary>"Reading the commits…", "main already has every commit of feature.", or null when the list has rows.</summary>
    public string? ListNote => IsLoading ? "Reading the commits…"
        : Candidates is { Candidates.Count: 0 } && Selected is { } source ? $"{Context.Current} already has every commit of {source.Name}." : null;

    public string? More => Candidates is { More: > 0 } read ? $"and {read.More} more" : null;

    /// <summary>"3 commits, applied oldest first", or what to do first.</summary>
    public string Summary => Rows.Ticked.Count switch
    {
        0 => "Tick the commits to cherry-pick.",
        1 => "1 commit",
        var count => $"{count} commits, applied oldest first"
    };

    public Callout? LeftoverCallout => Candidates is { HasLeftover: true }
        ? new Callout(CalloutKind.Info, "An earlier cherry-pick or revert left a list of commits behind. Starting clears it.")
        : null;

    public string? DirtyNote => Context.IsDirty
        ? "You have uncommitted changes. They stay as they are; if a picked commit changes one of those files, Git refuses and nothing changes."
        : null;

    /// <summary>Why the pick cannot run: the repository's state or the read's problem.</summary>
    public string? Problem { get; private set; }

    public Callout? ProblemCallout => Problem is { } text ? new Callout(CalloutKind.Warn, text) : null;

    public bool CanSubmit => Problem is null && !IsLoading && Candidates is not null && Rows.Ticked.Count > 0;

    public bool IsWarning => Check.HasConflict;

    public CherryPickRequest? Request => Candidates is { } read && Rows.Ticked is { Count: > 0 } ticked
        ? new CherryPickRequest(ticked, SourceLine, read.HasLeftover)
        : null;

    /// <summary><c>git cherry-pick --empty=drop [-x] &lt;id&gt; …</c>, oldest first, ids shortened.</summary>
    public string Command => Request is { } request && Candidates is { } read
        ? "git " + string.Join(' ', CommitActionCommand.CherryPick(request, read.Candidates.Select(candidate => candidate.Commit.Id).ToList(), Context.CanDropEmpty)
            .Select(argument => CommitActionCommand.IsCommitId(argument) && argument.Length > 7 ? argument[..7] : argument))
        : "git cherry-pick";

    /// <summary>Selects the option named <paramref name="name"/> (a branch name or full ref); with none, nothing is chosen.</summary>
    public void Preselect(string? name)
    {
        if (_all.FirstOrDefault(option => option.Name == name || option.Branch.FullRef == name) is { } match)
        {
            Choose(match);
        }
        else
        {
            Problem = Context.Refusal;
            Notify();
        }
    }

    public void Cancel()
    {
        _loading?.Cancel();
        Check.Cancel();
    }

    partial void OnFilterChanged(string value)
    {
        Options = Filtered();
        OnPropertyChanged(nameof(Options));
        OnPropertyChanged(nameof(HasNoMatch));
        if (Selected is null || !Options.Contains(Selected))
        {
            Choose(Options.FirstOrDefault(option => option.Name == value.Trim()) ?? Options.FirstOrDefault());
        }
    }

    private IReadOnlyList<MergeSourceOption> Filtered() =>
        _all.Where(option => BranchFilterViewModel.Matches(option.Name, Filter.Trim())).Take(OptionLimit).ToList();

    private void Choose(MergeSourceOption? option)
    {
        if (ReferenceEquals(option, Selected))
        {
            return;
        }

        if (Selected is not null)
        {
            Selected.IsSelected = false;
        }

        Selected = option;
        if (option is not null)
        {
            option.IsSelected = true;
        }

        _ = LoadAsync(option);
    }

    private async Task LoadAsync(MergeSourceOption? option)
    {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        (Candidates, Problem, IsLoading) = (null, Context.Refusal, option is not null);
        Rows.Load(null, Context.Current, Context.Now);
        if (option is null)
        {
            return;
        }

        try
        {
            var result = await _workflow.CandidatesAsync(option.Branch.FullRef, loading.Token);
            if (!loading.IsCancellationRequested)
            {
                (Candidates, Problem, IsLoading) = (result.Preview, Context.Refusal ?? result.Problem, false);
                Rows.Load(result.Preview, Context.Current, Context.Now);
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

    private void OnTicksChanged()
    {
        Notify();
        _ = Check.RequestAsync(Candidates, Rows.Ticked);
    }

    private void Notify()
    {
        foreach (var name in new[] { nameof(Selected), nameof(Candidates), nameof(IsLoading), nameof(ListTitle), nameof(ListNote), nameof(More), nameof(Summary), nameof(LeftoverCallout), nameof(Problem), nameof(ProblemCallout), nameof(CanSubmit), nameof(IsWarning), nameof(Request), nameof(Command) })
        {
            OnPropertyChanged(name);
        }
    }
}
