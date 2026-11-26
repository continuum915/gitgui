using GitGui.App.Commands;
using GitGui.Application.Commit;
using GitGui.Application.Sessions;
using GitGui.Domain.App;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>Commit message draft (per repository) and the commit intent.</summary>
public sealed class CommitViewModel : ViewModelBase
{
    private readonly ICommitWorkflow _workflow;
    private readonly ICommitDraftService _drafts;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly DraftAutosaver _autosaver;
    private RepositorySnapshot? _snapshot;
    private string _summary = string.Empty;
    private string _body = string.Empty;
    private CommitDraft _aside = CommitDraft.Empty;
    private readonly MergeMessagePrefill _prefill;

    public CommitViewModel(
        ICommitWorkflow workflow,
        ICommitDraftService drafts,
        IRepositorySessionService sessions,
        OperationStateViewModel state,
        AmendViewModel amend)
    {
        _workflow = workflow;
        _drafts = drafts;
        _sessions = sessions;
        _state = state;
        Amend = amend;
        _autosaver = new DraftAutosaver(drafts);
        _prefill = new MergeMessagePrefill(workflow);
        _snapshot = sessions.Current;
        Amend.Started += OnAmendStarted;
        Amend.Stopped += OnAmendStopped;

        CommitCommand = new AsyncActionCommand(_ => CommitAsync(), state.Report, _ => Hint is null);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnAvailabilityChanged;
    }

    /// <summary>Git's convention: a summary should fit 50 characters and must not pass 72.</summary>
    public const int SummarySoftLimit = 50;

    public const int SummaryLimit = 72;

    /// <summary>Raised after Git confirmed a commit, so the Changes list can select its first file.</summary>
    public event EventHandler? Committed;

    /// <summary>Raised when the summary box should take focus (the palette's "Commit…").</summary>
    public event EventHandler? FocusRequested;

    public AsyncActionCommand CommitCommand { get; }

    /// <summary>The Amend checkbox; while ticked the composer holds the last commit's message and the draft waits aside.</summary>
    public AmendViewModel Amend { get; }

    public void RequestFocus() => FocusRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Set by the shell's follow-ups: "Force push…" for the toast after amending a pushed commit.</summary>
    public Func<ToastAction?>? ForcePushOffer { get; set; }

    public string Summary
    {
        get => _summary;
        set => Edit(ref _summary, value, nameof(Summary));
    }

    public string Body
    {
        get => _body;
        set => Edit(ref _body, value, nameof(Body));
    }

    /// <summary>Why committing is unavailable right now, or null when it is available.</summary>
    public string? Hint => CommitAvailability.Reason(_snapshot, _summary, _state.IsBusy, Amend.IsAmending);

    public string CommitTooltip => Hint ?? $"{CommitLabel} (Ctrl+Enter)";

    /// <summary>"Commit N files to &lt;branch&gt;", or "Stage changes to commit" while nothing is staged.</summary>
    public string CommitLabel => Amend.IsAmending ? Amend.ButtonLabel(_snapshot) : CommitAvailability.Label(_snapshot);

    public string SummaryCounter => $"{_summary.Length}/{SummaryLimit}";

    public bool IsSummaryLong => _summary.Length > SummarySoftLimit && !IsSummaryTooLong;

    public bool IsSummaryTooLong => _summary.Length > SummaryLimit;

    private void Edit(ref string field, string value, string name)
    {
        if (!SetField(ref field, value, name))
        {
            return;
        }

        if (name == nameof(Summary))
        {
            Raise(nameof(SummaryCounter));
            Raise(nameof(IsSummaryLong));
            Raise(nameof(IsSummaryTooLong));
        }

        OnAvailabilityChanged(this, EventArgs.Empty);

        // The amend message is not a draft: the draft is kept aside and comes back when Amend is unticked.
        if (_snapshot is not null && !Amend.IsAmending)
        {
            _autosaver.Schedule(_snapshot.Session.Root, new CommitDraft(_summary, _body));
        }
    }

    private async Task CommitAsync()
    {
        if (_snapshot is not { } snapshot)
        {
            return;
        }

        var submitted = new CommitDraft(Summary, Body);
        var amending = Amend.IsAmending;
        var pushed = amending && Amend.IsPushed;
        if (amending && !await Amend.ConfirmAsync(submitted.Summary))
        {
            return;
        }

        var outcome = await _workflow.CommitAsync(
            new CommitRequest(snapshot.Session.Id, snapshot.Revision, submitted.Summary, submitted.Body) { Amend = amending });
        _state.Show(outcome, pushed && outcome.IsSuccess ? ForcePushOffer?.Invoke() : null);

        // Clear only a confirmed commit, and only text that is still exactly what was submitted. After an amend the
        // checkbox clears and the draft that was set aside comes back instead.
        if (outcome.IsSuccess || outcome.WriteCompleted)
        {
            if (amending)
            {
                Amend.Stop();
            }
            else
            {
                ClearIfUnchanged(submitted);
            }

            Committed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnAmendStarted(object? sender, GitLastCommit commit)
    {
        _aside = new CommitDraft(_summary, _body);
        Show(new CommitDraft(commit.Summary, commit.Body));
    }

    private void OnAmendStopped(object? sender, EventArgs e) => Show(_aside);

    // Replaces the text without saving it as the draft.
    private void Show(CommitDraft text)
    {
        SetField(ref _summary, text.Summary, nameof(Summary));
        SetField(ref _body, text.Body, nameof(Body));
        Raise(nameof(SummaryCounter));
        Raise(nameof(IsSummaryLong));
        Raise(nameof(IsSummaryTooLong));
        OnAvailabilityChanged(this, EventArgs.Empty);
    }

    private void ClearIfUnchanged(CommitDraft submitted)
    {
        if (_summary == submitted.Summary && _body == submitted.Body)
        {
            Summary = string.Empty;
            Body = string.Empty;
        }
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) =>
        RunOnUiContext(() => _ = SwitchAsync(snapshot));

    // A different repository has its own draft: save the old one, then show the new one.
    private async Task SwitchAsync(RepositorySnapshot? snapshot)
    {
        var previous = _snapshot;
        var previousRoot = previous?.Session.Root;
        var nextRoot = snapshot?.Session.Root;
        _snapshot = snapshot;

        if (nextRoot is not null && !string.Equals(previousRoot, nextRoot, StringComparison.OrdinalIgnoreCase))
        {
            _autosaver.Flush();
            var draft = await _drafts.LoadAsync(nextRoot);
            SetField(ref _summary, draft.Summary, nameof(Summary));
            SetField(ref _body, draft.Body, nameof(Body));
        }

        await FollowMergeAsync(previous, snapshot);
        OnAvailabilityChanged(this, EventArgs.Empty);
    }

    // During a merge (or after a squash) an empty composer gets Git's prepared message; an abort takes it away again.
    private async Task FollowMergeAsync(RepositorySnapshot? previous, RepositorySnapshot? snapshot)
    {
        if (MergeMessagePrefill.Ended(previous, snapshot))
        {
            if (_prefill.Prefilled == new CommitDraft(_summary, _body))
            {
                Show(CommitDraft.Empty);
            }

            _prefill.Forget();
        }

        if (snapshot is not null && await _prefill.NextAsync(snapshot, _summary.Length == 0 && _body.Length == 0, Amend.IsAmending) is { } message)
        {
            Show(message);
        }
    }

    private void OnAvailabilityChanged(object? sender, EventArgs e)
    {
        CommitCommand.RaiseCanExecuteChanged();
        Raise(nameof(Hint));
        Raise(nameof(CommitTooltip));
        Raise(nameof(CommitLabel));
    }

    protected override void OnDisposed()
    {
        Amend.Started -= OnAmendStarted;
        Amend.Stopped -= OnAmendStopped;
        Amend.Dispose();
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnAvailabilityChanged;
        _autosaver.Flush();
    }
}
