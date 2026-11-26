using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.Identity;
using GitGui.Application.Sessions;
using GitGui.Domain.Identity;

namespace GitGui.App.ViewModels;

/// <summary>
/// The status bar's identity chip: who the open repository commits as and how
/// its main remote signs in ("hubot · GitHub SSH"). Re-read whenever the snapshot changes, which includes the
/// focus refresh, so an edit made in a terminal shows up on return. Click, Enter or the palette opens the panel. Saved
/// identities name the author and flag a push account that belongs to a different identity.
/// </summary>
public sealed class IdentityChipViewModel : ViewModelBase
{
    private readonly IIdentityWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private CancellationTokenSource? _reading;
    private Task _read = Task.CompletedTask;
    private (Guid Session, IdentityResult Result)? _last;
    private bool _isLoading;

    public IdentityChipViewModel(IIdentityWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay, IdentitiesViewModel identities)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        Identities = identities;
        Switch = new IdentitySwitchViewModel(workflow, sessions, state, overlay, identities);
        OpenCommand = new RelayCommand(() => Background.Run(OpenAsync, _state.Report), () => HasRepository);
        _sessions.SnapshotChanged += OnSnapshotChanged;
        Identities.Changed += OnSavedChanged;
        Switch.Switched += OnSwitched;
        Reload();
    }

    /// <summary>Settings → "Identities…": the saved identities this chip names the halves by.</summary>
    public IdentitiesViewModel Identities { get; }

    /// <summary>"Switch identity…": from the panel and the palette.</summary>
    public IdentitySwitchViewModel Switch { get; }

    public bool HasRepository => _workflow.CurrentSession is not null;

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetField(ref _isLoading, value);
    }

    /// <summary>The identity of the open repository, once read.</summary>
    public RepositoryIdentity? Identity => Current?.Identity;

    /// <summary>Which saved identity each half belongs to.</summary>
    public IdentityMatch Match => Identity is { } identity ? IdentityMatch.For(identity, Identities.Saved) : IdentityMatch.None;

    /// <summary>The author and a remote belong to different saved identities: the chip shows a warning icon.</summary>
    public bool HasMismatch => Match.Mismatch is not null;

    public string Text => Identity is { } identity ? IdentityText.Chip(identity, Match) : Current?.Message is null ? "Reading identity…" : "Identity unavailable";

    public string Tip => Identity is { } identity
        ? IdentityText.ChipTip(identity, Match)
        : Current?.Message ?? "Reading who this repository commits and pushes as.";

    public string AutomationName => $"Repository identity: {Text}";

    /// <summary>Opens the Identity panel (after the read in progress, if any).</summary>
    public IRelayCommand OpenCommand { get; }

    /// <summary>The latest read, while it is for the open repository.</summary>
    private IdentityResult? Current => _last is { } last && last.Session == _workflow.CurrentSession ? last.Result : null;

    /// <summary>Reads again; a newer read replaces one in progress.</summary>
    public void Reload()
    {
        _reading?.Cancel();
        _reading = null;
        if (_workflow.CurrentSession is not { } session)
        {
            IsLoading = false;
            RaiseAll();
            return;
        }

        var source = _reading = new CancellationTokenSource();
        IsLoading = true;
        RaiseAll();
        _read = ReadAsync(session, source);
    }

    /// <summary>Waits for the read in progress, if any (tests and the panel).</summary>
    public Task WhenReadAsync() => _read;

    private async Task ReadAsync(Guid session, CancellationTokenSource source)
    {
        IdentityResult result;
        try
        {
            result = await _workflow.ReadAsync(session, source.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        RunOnUiContext(() =>
        {
            if (source.IsCancellationRequested || result.IsObsolete)
            {
                return;
            }

            _last = (session, result);
            IsLoading = false;
            RaiseAll();
        });
    }

    private async Task OpenAsync()
    {
        await _read;
        if (!HasRepository)
        {
            return;
        }

        var session = _workflow.CurrentSession!.Value;
        var dialog = IdentityPanelDialog.Create(
            _sessions.Current?.Session.Root, Identity, Current?.Message, Match, remote => _workflow.CheckAsync(session, remote), _state.Report);
        if (await _overlay.ShowAsync(dialog) == IdentityPanelDialog.SwitchResult)
        {
            await Switch.OpenAsync();
        }
    }

    private void RaiseAll()
    {
        foreach (var name in new[] { nameof(HasRepository), nameof(Identity), nameof(Match), nameof(HasMismatch), nameof(Text), nameof(Tip), nameof(AutomationName) })
        {
            Raise(name);
        }

        RunOnUiContext(() =>
        {
            OpenCommand.NotifyCanExecuteChanged();
            Switch.OpenCommand.NotifyCanExecuteChanged();
        });
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => RunOnUiContext(Reload);

    private void OnSavedChanged(object? sender, EventArgs e) => RaiseAll();

    // A config write may leave the status (and so the snapshot) unchanged: read the identity again regardless.
    private void OnSwitched(object? sender, EventArgs e) => RunOnUiContext(Reload);

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        Identities.Changed -= OnSavedChanged;
        Switch.Switched -= OnSwitched;
        Identities.Dispose();
        _reading?.Cancel();
    }
}
