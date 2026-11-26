using System.Windows.Input;
using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>Fetch/pull/push intents and their availability for the open repository.</summary>
public sealed class RemoteViewModel : ViewModelBase
{
    private readonly IFetchWorkflow _fetch;
    private readonly IPullWorkflow _pull;
    private readonly IPushWorkflow _push;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private RepositorySnapshot? _snapshot;
    private (Guid Session, DateTimeOffset At)? _fetched;

    public RemoteViewModel(
        RemoteWorkflows workflows,
        IRepositorySessionService sessions,
        OperationStateViewModel state,
        ForcePushViewModel forcePush,
        LockFileViewModel lockFile)
    {
        (_fetch, _pull, _push) = (workflows.Fetch, workflows.Pull, workflows.Push);
        ForcePush = forcePush;
        LockFile = lockFile;
        _sessions = sessions;
        _state = state;
        _snapshot = sessions.Current;

        FetchCommand = new AsyncActionCommand(_ => RunAsync(_fetch.FetchAsync, fetches: true), state.Report, _ => Hint is null);
        PullCommand = new AsyncActionCommand(_ => RunAsync(_pull.PullAsync, fetches: true, DivergedAction, DivergedRebaseAction), state.Report, _ => PullHint is null);
        PushCommand = new AsyncActionCommand(_ => RunAsync(_push.PushAsync, fetches: false, RefusedAction), state.Report, _ => PushHint is null);
        ForcePush.FetchCommand = FetchCommand;
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnAvailabilityChanged;
    }

    public AsyncActionCommand FetchCommand { get; }

    public AsyncActionCommand PullCommand { get; }

    public AsyncActionCommand PushCommand { get; }

    /// <summary>Force push behind a warning (the Push menu, toasts and the palette).</summary>
    public ForcePushViewModel ForcePush { get; }

    /// <summary>"Remove lock file…" behind a warning, for a failure caused by a lock file Git found in its way.</summary>
    public LockFileViewModel LockFile { get; }

    /// <summary>Set by <see cref="FollowUps"/>: the toast action for a failure that names a lock file, or null.</summary>
    public Func<OperationOutcome, ToastAction?>? LockFileOffer { get; set; }

    /// <summary>After Git refused a push (it ran and said no: non-fast-forward, diverged): "Force push…".</summary>
    public ToastAction? RefusedAction(OperationOutcome outcome) =>
        outcome.Status == OperationStatus.Rejected && outcome.Details is not null ? ForcePush.Offer() : null;

    /// <summary>"Fetch" on a cancelled fetch's toast, or a push cancelled after it had sent everything: fetching settles what is unknown.</summary>
    public ToastAction? FetchOffer(OperationOutcome outcome) => outcome.SuggestsFetch ? new ToastAction("Fetch", FetchCommand) : null;

    /// <summary>Why fetching is unavailable right now, or null when it is available.</summary>
    public string? Hint => RemoteAvailability.Reason(_snapshot, _state.IsBusy);

    /// <summary>Why pulling is unavailable right now, or null when it is available.</summary>
    public string? PullHint => RemoteAvailability.PullReason(_snapshot, _state.IsBusy);

    public string PullLabel => RemoteAvailability.PullLabel(_snapshot);

    /// <summary>Why pushing is unavailable right now, or null when it is available.</summary>
    public string? PushHint => RemoteAvailability.PushReason(_snapshot, _state.IsBusy);

    public string PushLabel => RemoteAvailability.PushLabel(_snapshot);

    /// <summary>Commits to push, shown as a badge on Push; null when none.</summary>
    public string? PushBadge => RemoteAvailability.PushBadge(_snapshot);

    public bool HasPushBadge => PushBadge is not null;

    public string FetchTooltip => Hint ?? "Download remote changes without changing your files";

    public string PullTooltip => PullHint ?? RemoteAvailability.PullExplanation(_snapshot);

    public string PushTooltip => PushHint ?? RemoteAvailability.PushExplanation(_snapshot);

    /// <summary>Opens the merge dialog (parameter: the branch to preselect). Set by the toolbar; offered after a diverged pull.</summary>
    public ICommand? MergeCommand { get; set; }

    /// <summary>
    /// After a pull that did not complete with the branch both ahead of and behind its upstream (diverged, read from the
    /// refreshed status rather than Git's text): "Merge origin/main…", which opens the merge dialog on the upstream.
    /// </summary>
    public ToastAction? DivergedAction(OperationOutcome outcome) =>
        !outcome.IsSuccess && MergeCommand is { } merge && outcome.Snapshot?.Status.Branch is { AheadBy: > 0, BehindBy: > 0, Upstream: { } upstream }
            ? new ToastAction($"Merge {upstream}…", merge, $"refs/remotes/{upstream}")
            : null;

    /// <summary>Opens the rebase dialog (parameter: the branch to preselect). Set by the toolbar; offered after a diverged pull.</summary>
    public ICommand? RebaseCommand { get; set; }

    /// <summary>Next to <see cref="DivergedAction"/>: "Rebase onto origin/main…", the rebase dialog on the upstream.</summary>
    public ToastAction? DivergedRebaseAction(OperationOutcome outcome) =>
        DivergedAction(outcome) is not null && RebaseCommand is { } rebase && outcome.Snapshot?.Status.Branch.Upstream is { } upstream
            ? new ToastAction($"Rebase onto {upstream}…", rebase, $"refs/remotes/{upstream}")
            : null;

    /// <summary>When this app last fetched (or pulled) the open repository in this session; null when it has not.</summary>
    public DateTimeOffset? LastFetchedAt => _fetched is { } fetched && fetched.Session == _snapshot?.Session.Id ? fetched.At : null;

    private async Task RunAsync(Func<RemoteActionRequest, CancellationToken, Task<OperationOutcome>> action, bool fetches, Func<OperationOutcome, ToastAction?>? follow = null, Func<OperationOutcome, ToastAction?>? second = null)
    {
        if (_snapshot is not { } snapshot)
        {
            return;
        }

        var progress = new Progress<GitProgress>(report => _state.Progress = report);
        var outcome = await action(new RemoteActionRequest(snapshot.Session.Id, snapshot.Revision, progress), CancellationToken.None);
        _state.Show(outcome, FetchOffer(outcome) ?? LockFileOffer?.Invoke(outcome) ?? follow?.Invoke(outcome), second?.Invoke(outcome));
        if (outcome.IsSuccess && fetches)
        {
            _fetched = (snapshot.Session.Id, DateTimeOffset.Now);
            Raise(nameof(LastFetchedAt));
        }
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot)
    {
        _snapshot = snapshot;
        OnAvailabilityChanged(this, EventArgs.Empty);
    }

    private void OnAvailabilityChanged(object? sender, EventArgs e)
    {
        FetchCommand.RaiseCanExecuteChanged();
        PullCommand.RaiseCanExecuteChanged();
        PushCommand.RaiseCanExecuteChanged();
        Raise(nameof(Hint));
        Raise(nameof(PullHint));
        Raise(nameof(PullLabel));
        Raise(nameof(PushHint));
        Raise(nameof(PushLabel));
        Raise(nameof(PushBadge));
        Raise(nameof(HasPushBadge));
        Raise(nameof(FetchTooltip));
        Raise(nameof(PullTooltip));
        Raise(nameof(PushTooltip));
        Raise(nameof(LastFetchedAt));
    }

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnAvailabilityChanged;
        ForcePush.Dispose();
        LockFile.Dispose();
    }
}

/// <summary>The remote workflows the toolbar's Fetch, Pull and Push run.</summary>
public sealed record RemoteWorkflows(IFetchWorkflow Fetch, IPullWorkflow Pull, IPushWorkflow Push);
