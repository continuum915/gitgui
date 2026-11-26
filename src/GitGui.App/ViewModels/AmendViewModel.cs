using GitGui.Application.Commit;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The composer's Amend checkbox. Ticking it reads the last commit and raises <see cref="Started"/> so the composer can
/// show that commit's message (keeping the draft aside); unticking, or HEAD moving, raises <see cref="Stopped"/>. A pushed
/// commit is amended only after a danger confirmation.
/// </summary>
public sealed class AmendViewModel : ViewModelBase
{
    private readonly ICommitWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private GitAmendInfo? _info;
    private bool _isAmending;
    private int _starts;

    public AmendViewModel(ICommitWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        _sessions.SnapshotChanged += OnSnapshotChanged;
    }

    /// <summary>The last commit was read; its message goes into the composer.</summary>
    public event EventHandler<GitLastCommit>? Started;

    /// <summary>Amend was unticked (by the user, after amending, or because HEAD moved); the draft comes back.</summary>
    public event EventHandler? Stopped;

    /// <summary>The checkbox. Ticking it starts reading the last commit; it shows ticked once that is read.</summary>
    public bool IsAmending
    {
        get => _isAmending;
        set
        {
            if (value && !_isAmending)
            {
                _ = StartAsync();
            }
            else if (!value && _isAmending)
            {
                Stop();
            }
            else
            {
                Raise();
            }
        }
    }

    /// <summary>Why the checkbox is unavailable (no commits yet, a merge or rebase in progress), or null.</summary>
    public string? Unavailable => _sessions.Current switch
    {
        null => "Open a repository to amend its last commit.",
        { Status.Branch.IsUnborn: true } => "There is no commit to amend yet.",
        { Status: var status } when status.InProgressOperation != GitOperationKind.None || status.HasConflicts =>
            "Resolve the in-progress merge/rebase or conflicts before amending.",
        _ => null
    };

    public bool CanAmend => Unavailable is null;

    /// <summary>The commit being amended is already on a remote, so pushing afterwards needs a force push.</summary>
    public bool IsPushed => _info?.IsPushed == true;

    public string Tooltip => Unavailable ?? "Replace the last commit with the staged changes and this message";

    /// <summary>"Amending a1b2c3d · Fix rounding (2 hours ago)" above the button while ticked.</summary>
    public string Description => _info is { Commit: var commit }
        ? $"Amending {commit.ShortId} · {commit.Summary} ({RelativeAge.Long(commit.Date, DateTimeOffset.Now)})"
        : string.Empty;

    /// <summary>"Amend a1b2c3d", or "Amend a1b2c3d with N files" when something is staged.</summary>
    public string ButtonLabel(RepositorySnapshot? snapshot)
    {
        var staged = snapshot?.Status.Files.Count(file => file.HasStagedChange) ?? 0;
        var id = _info?.Commit.ShortId ?? "last commit";
        return staged == 0 ? $"Amend {id}" : $"Amend {id} with {staged} {(staged == 1 ? "file" : "files")}";
    }

    /// <summary>True to go ahead: always for a local commit; for a pushed one, only after the danger confirmation.</summary>
    public async Task<bool> ConfirmAsync(string summary)
    {
        if (_info is not { IsPushed: true } info)
        {
            return true;
        }

        var dialog = DialogViewModel.Destructive(
            $"Amend pushed commit {info.Commit.ShortId}?",
            $"{info.Commit.ShortId} is already on {string.Join(", ", info.RemoteBranches)}. Amending rewrites it: pushing afterwards needs a force push, and anyone who pulled it must recover.",
            $"git commit --amend -m \"{summary}\"",
            "Amend anyway");
        return await _overlay.ShowAsync(dialog) == DialogViewModel.Confirmed;
    }

    public void Stop()
    {
        if (!_isAmending)
        {
            return;
        }

        _starts++;
        _info = null;
        SetField(ref _isAmending, false, nameof(IsAmending));
        Raise(nameof(Description));
        Stopped?.Invoke(this, EventArgs.Empty);
    }

    private async Task StartAsync()
    {
        var start = ++_starts;
        if (_sessions.Current is not { } snapshot || !CanAmend)
        {
            Raise(nameof(IsAmending));
            return;
        }

        var info = await ReadAsync(snapshot);
        if (start != _starts || info is null)
        {
            Raise(nameof(IsAmending));
            return;
        }

        _info = info;
        SetField(ref _isAmending, true, nameof(IsAmending));
        Raise(nameof(Description));
        Started?.Invoke(this, info.Commit);
    }

    private async Task<GitAmendInfo?> ReadAsync(RepositorySnapshot snapshot)
    {
        try
        {
            return await _workflow.LoadAmendAsync(snapshot);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _state.Report(exception);
            return null;
        }
    }

    // Amending always rewrites HEAD: when HEAD moves (a commit, a switch, another repository), the shown commit is stale.
    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) =>
        RunOnUiContext(() =>
        {
            if (_info is not null && snapshot?.Status.Branch.HeadId != _info.Commit.Id)
            {
                Stop();
            }

            Raise(nameof(Unavailable));
            Raise(nameof(CanAmend));
            Raise(nameof(Tooltip));
        });

    protected override void OnDisposed() => _sessions.SnapshotChanged -= OnSnapshotChanged;
}
