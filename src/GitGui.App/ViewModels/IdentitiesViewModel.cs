using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.Identity;
using GitGui.Domain.Identity;

namespace GitGui.App.ViewModels;

/// <summary>
/// Settings → Identities: the saved list the chip and panel name identities by, and the page that manages it (shown in the
/// Settings dialog, which the shell attaches through <see cref="Open"/>). <see cref="Changed"/> fires on the UI thread after a save.
/// </summary>
public sealed class IdentitiesViewModel : ViewModelBase
{
    private readonly ISavedIdentitiesWorkflow _workflow;
    private readonly OperationStateViewModel _state;

    public IdentitiesViewModel(ISavedIdentitiesWorkflow workflow, OperationStateViewModel state)
    {
        _workflow = workflow;
        _state = state;
        OpenCommand = new RelayCommand(() => Background.Run(() => Open?.Invoke() ?? Task.CompletedTask, _state.Report));
        _workflow.Changed += OnWorkflowChanged;
    }

    public event EventHandler? Changed;

    public IReadOnlyList<SavedIdentity> Saved => _workflow.Identities;

    /// <summary>Opens Settings on its Identities page.</summary>
    public IRelayCommand OpenCommand { get; }

    /// <summary>Shows the Identities page; set by the shell to open Settings there.</summary>
    public Func<Task>? Open { get; set; }

    /// <summary>The Identities page's list while Settings shows it, for tests.</summary>
    public IdentityListViewModel? List { get; private set; }

    /// <summary>A new list for the Identities page; it starts looking for accounts to suggest at once.</summary>
    public IdentityListViewModel CreateList()
    {
        var list = List = new IdentityListViewModel(_workflow, _state.Report);
        Background.Run(list.DetectAsync, _state.Report);
        return list;
    }

    /// <summary>Settings closed: the page's list is gone.</summary>
    public void ReleaseList() => List = null;

    private void OnWorkflowChanged(object? sender, EventArgs e) => RunOnUiContext(() => Changed?.Invoke(this, EventArgs.Empty));

    protected override void OnDisposed() => _workflow.Changed -= OnWorkflowChanged;
}
