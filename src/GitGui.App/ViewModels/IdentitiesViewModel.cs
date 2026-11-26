using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.Identity;
using GitGui.Domain.Identity;

namespace GitGui.App.ViewModels;

/// <summary>
/// Settings → "Identities…": the saved list the chip and panel
/// name identities by, and the dialog that manages it. <see cref="Changed"/> fires on the UI thread after a save.
/// </summary>
public sealed class IdentitiesViewModel : ViewModelBase
{
    private readonly ISavedIdentitiesWorkflow _workflow;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public IdentitiesViewModel(ISavedIdentitiesWorkflow workflow, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _state = state;
        _overlay = overlay;
        OpenCommand = new RelayCommand(() => Background.Run(OpenAsync, _state.Report));
        _workflow.Changed += OnWorkflowChanged;
    }

    public event EventHandler? Changed;

    public IReadOnlyList<SavedIdentity> Saved => _workflow.Identities;

    /// <summary>Opens the Identities dialog.</summary>
    public IRelayCommand OpenCommand { get; }

    /// <summary>The open dialog's body, for tests.</summary>
    public IdentityListViewModel? List { get; private set; }

    private async Task OpenAsync()
    {
        var list = List = new IdentityListViewModel(_workflow, _state.Report);
        var dialog = new DialogViewModel("Identities")
        {
            Subtitle = "Who you commit and push as. A repository's identity is named after these, with a warning when its author and push account differ.",
            Body = list,
            Width = 640,
            Note = "Removing an identity never changes a repository.",
        };
        dialog.AddButton("Close", "close", DialogButtonKind.Primary);
        var shown = _overlay.ShowAsync(dialog);
        await list.DetectAsync();
        await shown;
        List = null;
    }

    private void OnWorkflowChanged(object? sender, EventArgs e) => RunOnUiContext(() => Changed?.Invoke(this, EventArgs.Empty));

    protected override void OnDisposed() => _workflow.Changed -= OnWorkflowChanged;
}
