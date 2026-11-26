using System.Globalization;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>
/// The status bar (design, scaffold): branch, ahead/behind and a change summary on the left; repository path
/// and remote on the right; while busy, progress, the operation's name and Cancel. Messages go to toasts.
/// </summary>
public sealed class StatusBarViewModel : ViewModelBase
{
    private readonly IRepositorySessionService _sessions;
    private readonly RemoteViewModel _remote;
    private readonly Timer _clock;
    private RepositorySnapshot? _snapshot;

    public StatusBarViewModel(IRepositorySessionService sessions, OperationStateViewModel state, RemoteViewModel remote, OperationProgressViewModel progress, IdentityChipViewModel identity)
    {
        Identity = identity;
        _sessions = sessions;
        _remote = remote;
        State = state;
        Progress = progress;
        _snapshot = sessions.Current;
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _remote.PropertyChanged += OnRemoteChanged;

        // "fetched 3 minutes ago" ages while the window sits open.
        _clock = new Timer(_ => RunOnUiContext(() => Raise(nameof(Remote))), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
    }

    /// <summary>The busy slot: what is running, its progress, and Cancel.</summary>
    public OperationProgressViewModel Progress { get; }

    /// <summary>Who the repository commits and pushes as; opens the Identity panel.</summary>
    public IdentityChipViewModel Identity { get; }

    /// <summary>Busy flag and the latest message (shown as a toast by the overlay).</summary>
    public OperationStateViewModel State { get; }

    public bool HasRepository => _snapshot is not null;

    public string Branch => BranchPresentation.Branch(_snapshot);

    public bool HasUpstream => _snapshot?.Status.Branch.HasUpstream == true;

    public string Ahead => (_snapshot?.Status.Branch.AheadBy ?? 0).ToString(CultureInfo.InvariantCulture);

    public string Behind => (_snapshot?.Status.Branch.BehindBy ?? 0).ToString(CultureInfo.InvariantCulture);

    public string AheadBehindTip => HasUpstream
        ? $"Commits ahead of and behind {_snapshot!.Status.Branch.Upstream}, as of the last fetch."
        : string.Empty;

    /// <summary>"N changed files · M with staged changes"; a file with staged and unstaged edits counts once.</summary>
    public string ChangeSummary
    {
        get
        {
            if (_snapshot is null)
            {
                return string.Empty;
            }

            var changed = ChangeSections.Working(_snapshot).Concat(ChangeSections.Staged(_snapshot)).Concat(ChangeSections.Conflicts(_snapshot))
                .Select(file => file.Path).Distinct(StringComparer.Ordinal).Count();
            var staged = ChangeSections.Staged(_snapshot).Count;
            if (changed == 0)
            {
                return "No changes";
            }

            var files = changed == 1 ? "1 changed file" : $"{changed} changed files";
            return staged == 0 ? files : $"{files} · {staged} with staged changes";
        }
    }

    public string Note => BranchPresentation.Note(_snapshot);

    public string Path => _snapshot?.Session.Root ?? string.Empty;

    /// <summary>The upstream's remote ("origin"), with "· fetched 3 minutes ago" once this session has fetched or pulled.</summary>
    public string Remote
    {
        get
        {
            var upstream = _snapshot?.Status.Branch.Upstream;
            if (_snapshot is null)
            {
                return string.Empty;
            }

            var remote = string.IsNullOrWhiteSpace(upstream) ? "no upstream" : upstream.Split('/')[0];
            return _remote.LastFetchedAt is { } fetched ? $"{remote} · fetched {RelativeAge.Long(fetched, DateTimeOffset.Now)}" : remote;
        }
    }

    public string RemoteTip => HasUpstream ? $"Tracking {_snapshot!.Status.Branch.Upstream}" : "This branch has no upstream to push to or pull from.";

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot)
    {
        _snapshot = snapshot;
        foreach (var name in new[]
        {
            nameof(HasRepository), nameof(Branch), nameof(HasUpstream), nameof(Ahead), nameof(Behind), nameof(AheadBehindTip),
            nameof(ChangeSummary), nameof(Note), nameof(Path), nameof(Remote), nameof(RemoteTip)
        })
        {
            Raise(name);
        }
    }

    private void OnRemoteChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RemoteViewModel.LastFetchedAt))
        {
            Raise(nameof(Remote));
        }
    }

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _remote.PropertyChanged -= OnRemoteChanged;
        Identity.Dispose();
        _clock.Dispose();
        Progress.Dispose();
    }
}
