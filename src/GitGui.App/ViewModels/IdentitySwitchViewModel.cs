using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.Identity;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Switch identity…": reads the identity afresh, shows the exact changes
/// for the chosen saved identity, and applies them as one write. <see cref="Switched"/> lets the chip read the result.
/// </summary>
public sealed class IdentitySwitchViewModel
{
    private readonly IIdentityWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private readonly IdentitiesViewModel _identities;

    public IdentitySwitchViewModel(IIdentityWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay, IdentitiesViewModel identities)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        _identities = identities;
        OpenCommand = new RelayCommand(() => Background.Run(OpenAsync, _state.Report), () => _workflow.CurrentSession is not null);
    }

    public event EventHandler? Switched;

    public IRelayCommand OpenCommand { get; }

    /// <summary>The open dialog's body, for tests.</summary>
    public IdentitySwitchForm? Form { get; private set; }

    public async Task OpenAsync()
    {
        if (_sessions.Current is not { } snapshot)
        {
            return;
        }

        var read = await _workflow.ReadAsync(snapshot.Session.Id);
        if (read.Identity is not { } identity)
        {
            if (!read.IsObsolete)
            {
                _state.Show(OperationOutcome.Rejected(IdentityWorkflow.SwitchOperation, $"Couldn't read this repository's identity: {read.Message}") with { Details = read.Details });
            }

            return;
        }

        var form = Form = new IdentitySwitchForm(identity, _identities.Saved);
        var dialog = Dialog(form, snapshot);
        var chosen = await _overlay.ShowAsync(dialog);
        Form = null;
        if (chosen == "identities")
        {
            _identities.OpenCommand.Execute(null);
            return;
        }

        if (chosen != DialogViewModel.Confirmed || form.Plan is not { } plan)
        {
            return;
        }

        _state.Show(await _workflow.SwitchAsync(new SwitchIdentityRequest(snapshot.Session.Id, snapshot.Revision, plan)));
        Switched?.Invoke(this, EventArgs.Empty);
    }

    private static DialogViewModel Dialog(IdentitySwitchForm form, RepositorySnapshot snapshot)
    {
        var refusal = IdentityWorkflow.Refusal(snapshot.Status);
        var dialog = new DialogViewModel($"Switch identity for {IdentityWorkflow.Name(snapshot.Session.Root)}")
        {
            Subtitle = "Writes only this repository's own config. Global config, ~/.ssh/config and stored logins are never changed.",
            Body = form,
            Width = 640,
        };
        if (refusal is not null)
        {
            dialog.Callouts.Add(new Callout(CalloutKind.Warn, refusal));
        }

        if (!form.HasChoices)
        {
            dialog.Callouts.Add(new Callout(CalloutKind.Info, "There are no saved identities yet. Add the accounts you use in Settings → Identities…"));
            dialog.AddButton("Identities…", "identities");
        }

        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Apply", DialogViewModel.Confirmed, DialogButtonKind.Primary, () => refusal is null && form.HasChanges);
        form.PropertyChanged += (_, _) => dialog.RefreshButtons();
        return dialog;
    }
}
