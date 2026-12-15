using System.Windows.Input;
using GitGui.App.Commands;
using GitGui.Application.Sessions;
using GitGui.Application.Tags;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Check out… on a tag row. A tag is not a branch, so checking it out leaves no branch checked out (detached HEAD): the dialog
/// says so and recommends Create a branch here… (the History create-branch dialog, with the tag offered as its start), or
/// checks out detached. Git refuses, changing nothing, when uncommitted changes would be overwritten.
/// </summary>
public sealed class TagCheckOutViewModel : ViewModelBase
{
    public const string BranchResult = "branch";
    public const string DetachedResult = "detached";

    private readonly ITagWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public TagCheckOutViewModel(ITagWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        CheckOutCommand = new AsyncActionCommand(row => ShowAsync(row as SidebarTagRow), state.Report, row => Hint is null && row is SidebarTagRow);
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Parameter: a <see cref="SidebarTagRow"/>.</summary>
    public AsyncActionCommand CheckOutCommand { get; }

    /// <summary>Opens the create-branch dialog for a commit (its parameter: a <see cref="GitCommitSummary"/> with refs); set by the shell.</summary>
    public ICommand? CreateBranch { get; set; }

    /// <summary>What checking out does when local changes block it; set by the shell (null: Git decides).</summary>
    public SwitchStashViewModel? SwitchStash { get; set; }

    public string? Hint => RemoteAvailability.Reason(_sessions.Current, _state.IsBusy);

    /// <summary>The dialog for <paramref name="tag"/>: Cancel, Check out detached, or Create a branch here… (the default).</summary>
    public static DialogViewModel Dialog(GitTag tag)
    {
        var dialog = new DialogViewModel($"Check out {tag.Name}", DialogTone.Warning)
        {
            Subtitle = $"A tag isn't a branch. Checking out {tag.Name} leaves no branch checked out (a detached HEAD), so commits you make there belong to no branch and are easy to lose.",
            Command = $"git switch --detach refs/tags/{tag.Name}"
        };
        dialog.Callouts.Add(new Callout(CalloutKind.Info, $"To work from {tag.Name}, create a branch that starts at it instead."));
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Check out detached", DetachedResult);
        dialog.AddButton("Create a branch here…", BranchResult, DialogButtonKind.Primary);
        return dialog;
    }

    /// <summary>The tag's commit as History would show it, with the tag on it, for the create-branch dialog.</summary>
    public static GitCommitSummary Commit(GitTag tag) =>
        new(tag.CommitId, $"Tag {tag.Name}", string.Empty, tag.Date ?? DateTimeOffset.MinValue, [])
        {
            Refs = [new GitCommitRef(tag.Name, GitRefKind.Tag)]
        };

    private async Task ShowAsync(SidebarTagRow? row)
    {
        if (row is null || _sessions.Current is not { } snapshot)
        {
            return;
        }

        switch (await _overlay.ShowAsync(Dialog(row.Tag)))
        {
            case BranchResult:
                CreateBranch?.Execute(Commit(row.Tag));
                break;
            case DetachedResult:
                await CheckOutAsync(snapshot, row.Name);
                break;
        }
    }

    private async Task CheckOutAsync(RepositorySnapshot snapshot, string name)
    {
        var stash = SwitchStash is { } guard ? await guard.DecideAsync(snapshot.Status.Files, await _workflow.BlockersAsync(snapshot, name), name) : SwitchStashChoice.None;
        if (stash is { } choice)
        {
            _state.Show(await _workflow.CheckOutDetachedAsync(new TagCheckOutRequest(snapshot.Session.Id, snapshot.Revision, name) { Stash = choice }));
        }
    }

    private void OnBusyChanged(object? sender, EventArgs e) =>
        RunOnUiContext(() =>
        {
            CheckOutCommand.RaiseCanExecuteChanged();
            Raise(nameof(Hint));
        });

    protected override void OnDisposed() => _state.IsBusyChanged -= OnBusyChanged;
}
