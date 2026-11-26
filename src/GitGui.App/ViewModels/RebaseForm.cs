using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Application.Rebase;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>What the rebase dialog knows when it opens: the branch rebased, the working tree and the installed Git.</summary>
public sealed record RebaseContext(string Current, bool IsDirty, bool CanUpdateRefs, string? Refusal);

/// <summary>
/// Body of the rebase dialog: a filtered branch list, the preview of the chosen branch (read again whenever it changes:
/// the commits replayed, dropped and flattened counts, the first simulated conflict, the pushed-commits warning) and the
/// autostash choice when there are uncommitted changes.
/// </summary>
public sealed partial class RebaseForm : ObservableObject
{
    private const int OptionLimit = 8;

    private readonly IReadOnlyList<MergeSourceOption> _all;
    private readonly Func<string, CancellationToken, Task<RebasePreviewResult>> _preview;
    private readonly Action<Exception> _report;
    private CancellationTokenSource? _loading;

    [ObservableProperty]
    private string _filter = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Command), nameof(Request))]
    private bool _autoStash = true;

    public RebaseForm(RebaseContext context, IReadOnlyList<MergeSourceOption> branches, Func<string, CancellationToken, Task<RebasePreviewResult>> preview, Action<Exception> report)
    {
        Context = context;
        _all = branches;
        _preview = preview;
        _report = report;
        ChooseCommand = new RelayCommand<MergeSourceOption>(Choose);
        Options = Filtered();
    }

    public RebaseContext Context { get; }

    public IReadOnlyList<MergeSourceOption> Options { get; private set; }

    public bool HasNoMatch => Options.Count == 0;

    public MergeSourceOption? Selected { get; private set; }

    public RebasePreview? Preview { get; private set; }

    public bool IsLoading { get; private set; }

    public IRelayCommand<MergeSourceOption> ChooseCommand { get; }

    /// <summary>Set by the dialog: runs the rebase when the form can submit (Enter in the filter).</summary>
    public IRelayCommand? SubmitCommand { get; set; }

    public bool ShowsAutostash => Context.IsDirty;

    public string? PreviewLine => Preview is { } preview && Selected is { } onto
        ? RebasePreviewText.Line(preview, Context.Current, onto.Name)
        : IsLoading ? "Checking what the rebase would do…" : null;

    public IReadOnlyList<RebaseCommitRow> Commits => Preview is { } preview ? RebasePreviewText.Rows(preview) : [];

    public string? MoreCommits => Preview is { } preview ? RebasePreviewText.More(preview) : null;

    public IReadOnlyList<string> Notes => Preview is { } preview && Selected is { } onto ? RebasePreviewText.Notes(preview, onto.Name) : [];

    public string? ConflictLine => Preview is { } preview ? RebasePreviewText.Conflict(preview) : null;

    public IReadOnlyList<string> ConflictPaths => Preview is { } preview ? RebasePreviewText.Paths(preview) : [];

    public string? PushedWarning => Preview is { } preview ? RebasePreviewText.Pushed(preview) : null;

    public Callout? PushedCallout => PushedWarning is { } text ? new Callout(CalloutKind.Warn, text) : null;

    /// <summary>Why the rebase cannot run: the repository's state, the preview's problem, or nothing to rebase.</summary>
    public string? Problem { get; private set; }

    public Callout? ProblemCallout => Problem is { } text ? new Callout(CalloutKind.Warn, text) : null;

    public bool CanSubmit => Problem is null && Preview is { Kind: not RebasePreviewKind.UpToDate } && Selected is not null && !IsLoading;

    public bool IsWarning => ConflictLine is not null || PushedWarning is not null;

    public RebaseRequest? Request => Selected is { } onto ? new RebaseRequest(onto.Branch.FullRef, ShowsAutostash && AutoStash) : null;

    public string Command => Request is { } request
        ? "git " + string.Join(' ', RebaseCommand.Arguments(request, Preview?.OntoArgument ?? MergeCommand.ShortName(request.OntoRef), Context.CanUpdateRefs))
        : "git rebase";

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
            OnPreviewChanged();
        }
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

        _ = LoadPreviewAsync(option);
    }

    private async Task LoadPreviewAsync(MergeSourceOption? option)
    {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        (Preview, Problem, IsLoading) = (null, Context.Refusal, option is not null);
        OnPreviewChanged();
        if (option is null)
        {
            return;
        }

        try
        {
            var result = await _preview(option.Branch.FullRef, loading.Token);
            if (!loading.IsCancellationRequested)
            {
                (Preview, Problem, IsLoading) = (result.Preview, Context.Refusal ?? result.Problem, false);
                OnPreviewChanged();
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

    private void OnPreviewChanged()
    {
        foreach (var name in new[] { nameof(Selected), nameof(Preview), nameof(IsLoading), nameof(PreviewLine), nameof(Commits), nameof(MoreCommits), nameof(Notes), nameof(ConflictLine), nameof(ConflictPaths), nameof(PushedWarning), nameof(PushedCallout), nameof(Problem), nameof(ProblemCallout), nameof(CanSubmit), nameof(IsWarning), nameof(Request), nameof(Command) })
        {
            OnPropertyChanged(name);
        }
    }
}
