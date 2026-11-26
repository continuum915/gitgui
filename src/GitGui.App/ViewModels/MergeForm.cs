using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Application.Merge;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>A branch the merge dialog can merge in.</summary>
public sealed partial class MergeSourceOption : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public MergeSourceOption(GitBranch branch, string detail)
    {
        Branch = branch;
        Detail = detail;
    }

    public GitBranch Branch { get; }

    public string Name => Branch.Name;

    public string Detail { get; }
}

/// <summary>One of the four merge modes as a radio choice.</summary>
public sealed partial class MergeModeChoice : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public MergeModeChoice(MergeMode mode, string label)
    {
        Mode = mode;
        Label = label;
    }

    public MergeMode Mode { get; }

    public string Label { get; }
}

/// <summary>What the merge dialog knows when it opens: the branch merged into, the installed Git and the working tree.</summary>
public sealed record MergeContext(string Current, string GitVersion, MergeSupport Support, bool IsDirty, string? Refusal);

/// <summary>
/// Body of the merge dialog: a filtered branch list, the preview of the chosen branch (read again whenever it changes),
/// the mode, and the autostash choice when there are uncommitted changes.
/// </summary>
public sealed partial class MergeForm : ObservableObject
{
    private const int OptionLimit = 8;

    private readonly IReadOnlyList<MergeSourceOption> _all;
    private readonly Func<string, CancellationToken, Task<MergePreviewResult>> _preview;
    private readonly Action<Exception> _report;
    private CancellationTokenSource? _loading;

    [ObservableProperty]
    private string _filter = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsDirtyNote), nameof(Command))]
    private bool _autoStash = true;

    public MergeForm(MergeContext context, IReadOnlyList<MergeSourceOption> sources, MergeMode mode, Func<string, CancellationToken, Task<MergePreviewResult>> preview, Action<Exception> report)
    {
        Context = context;
        _all = sources;
        _preview = preview;
        _report = report;
        Modes = [new(MergeMode.Default, "Fast-forward when possible, otherwise a merge commit"), new(MergeMode.NoFastForward, "Always create a merge commit"),
            new(MergeMode.Squash, "Squash into one change, without a merge commit"), new(MergeMode.FastForwardOnly, "Fast-forward only")];
        foreach (var choice in Modes)
        {
            choice.IsSelected = choice.Mode == mode;
            choice.PropertyChanged += (_, _) => OnPreviewChanged();
        }

        ChooseCommand = new RelayCommand<MergeSourceOption>(Choose);
        Options = Filtered();
    }

    public MergeContext Context { get; }

    public IReadOnlyList<MergeModeChoice> Modes { get; }

    public IReadOnlyList<MergeSourceOption> Options { get; private set; }

    public bool HasNoMatch => Options.Count == 0;

    public MergeSourceOption? Selected { get; private set; }

    public MergePreview? Preview { get; private set; }

    public bool IsLoading { get; private set; }

    public IRelayCommand<MergeSourceOption> ChooseCommand { get; }

    /// <summary>Set by the dialog: runs the merge when the form can submit (Enter in the filter).</summary>
    public IRelayCommand? SubmitCommand { get; set; }

    public MergeMode Mode => Modes.FirstOrDefault(choice => choice.IsSelected)?.Mode ?? MergeMode.Default;

    public bool ShowsAutostash => Context.IsDirty && Context.Support.CanAutostash;

    public bool ShowsDirtyNote => Context.IsDirty && (!AutoStash || !Context.Support.CanAutostash);

    public string? PreviewLine => Preview is { } preview && Selected is { } source
        ? MergePreviewText.Line(preview, Mode, Context.Current, source.Name, Context.GitVersion)
        : IsLoading ? "Checking what the merge would do…" : null;

    public IReadOnlyList<string> ConflictPaths => Preview is { } preview ? MergePreviewText.Paths(preview) : [];

    public string? Alert => Preview is { } preview ? MergePreviewText.Alert(preview, Mode) : null;

    /// <summary>Why the merge cannot run: the repository's state, the preview's problem, or nothing to merge.</summary>
    public string? Problem { get; private set; }

    public bool CanSubmit => Problem is null && Preview is { Kind: not (MergePreviewKind.UpToDate or MergePreviewKind.Unrelated) } && Selected is not null && !IsLoading;

    public bool IsWarning => Alert is not null;

    public MergeRequest? Request => Selected is { } source ? new MergeRequest(source.Branch.FullRef, Mode, ShowsAutostash && AutoStash) : null;

    public string Command => Request is { } request
        ? "git " + string.Join(' ', MergeCommand.Arguments(request, Context.Support.CanAutostash, Preview?.SourceArgument ?? MergeCommand.ShortName(request.SourceRef)))
        : "git merge";

    /// <summary>Selects the option named <paramref name="name"/> (a branch name or full ref), or the first match of the filter.</summary>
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
        foreach (var name in new[] { nameof(Selected), nameof(Preview), nameof(IsLoading), nameof(Mode), nameof(PreviewLine), nameof(ConflictPaths), nameof(Alert), nameof(Problem), nameof(CanSubmit), nameof(IsWarning), nameof(Request), nameof(Command) })
        {
            OnPropertyChanged(name);
        }
    }
}
