using GitGui.App.Commands;
using GitGui.Application.Hosting;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// "Clone repository…" and "New repository…": the dialogs, then the workflow, whose result opens like Open repository.
/// Reached from the repository menu, the empty window and the palette.
/// </summary>
public sealed class RepositoryCreateViewModel : ViewModelBase
{
    private readonly IRepositoryCreateWorkflow _workflow;
    private readonly IRemoteRepositoryWorkflow _remote;
    private readonly RepositoryBarViewModel _repository;
    private readonly OverlayViewModel _overlay;
    private readonly OperationStateViewModel _state;

    public RepositoryCreateViewModel(IRepositoryCreateWorkflow workflow, IRemoteRepositoryWorkflow remote, RepositoryBarViewModel repository, OverlayViewModel overlay, OperationStateViewModel state)
    {
        _workflow = workflow;
        _remote = remote;
        _repository = repository;
        _overlay = overlay;
        _state = state;
        ShowCloneDialogCommand = new AsyncActionCommand(_ => CloneAsync(), state.Report, _ => CanStart);
        ShowNewDialogCommand = new AsyncActionCommand(_ => CreateAsync(), state.Report, _ => CanStart);
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Raised before a dialog opens, so the repository menu can close.</summary>
    public event EventHandler? Showing;

    public AsyncActionCommand ShowCloneDialogCommand { get; }

    public AsyncActionCommand ShowNewDialogCommand { get; }

    /// <summary>Why the commands cannot run now, for the palette.</summary>
    public string? Hint => _repository.IsGitMissing ? "Git is not available" : _state.IsBusy ? "Another operation is running" : null;

    private bool CanStart => !_state.IsBusy && !_repository.IsGitMissing;

    /// <summary>Where a new repository goes by default: the folder holding the most recently opened one.</summary>
    public string DefaultLocation()
    {
        var recent = _repository.Recents.FirstOrDefault() ?? _repository.ActiveRoot;
        var trimmed = recent.TrimEnd('\\', '/');
        var cut = trimmed.LastIndexOfAny(['\\', '/']);
        return cut > 0 ? trimmed[..cut] : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    private async Task CloneAsync()
    {
        Showing?.Invoke(this, EventArgs.Empty);
        var (dialog, form) = CloneDialog();
        var answer = await _overlay.ShowAsync(dialog);
        form.Browser?.Dispose(); // stops a read still running
        if (answer != DialogViewModel.Confirmed || !form.CanSubmit)
        {
            return;
        }

        var progress = new Progress<GitProgress>(report => _state.Progress = report);
        Finish(await _workflow.CloneAsync(new CloneRequest(form.Url, form.Location, form.FolderName), progress));
    }

    private async Task CreateAsync()
    {
        Showing?.Invoke(this, EventArgs.Empty);
        var (dialog, form) = NewDialog();
        if (await _overlay.ShowAsync(dialog) == DialogViewModel.Confirmed && form.CanSubmit)
        {
            Finish(await _workflow.InitAsync(new NewRepositoryRequest(form.Location, form.FolderName, NewRepositoryForm.InitialBranch)));
        }
    }

    public (DialogViewModel Dialog, CloneForm Form) CloneDialog() =>
        Dialog("Clone repository", "Copy a repository from a URL (or a folder on this computer) and open it here.", "Clone",
            (submit, location) =>
            {
                CloneForm? form = null;
                form = new CloneForm(location, _workflow.InspectTarget, submit, _state.Report)
                {
                    Browser = new RemoteRepositoryPickerViewModel(_remote, url => form!.Url = url, _state.Report)
                };
                return form;
            },
            width: 640);

    public (DialogViewModel Dialog, NewRepositoryForm Form) NewDialog() =>
        Dialog("New repository", "Create an empty Git repository in a folder and open it. Its first branch is main.", "Create",
            (submit, location) => new NewRepositoryForm(location, _workflow.InspectTarget, submit, _state.Report));

    private (DialogViewModel Dialog, TForm Form) Dialog<TForm>(string title, string subtitle, string action, Func<Action, string, TForm> make, double width = 560)
        where TForm : CreateTargetForm
    {
        DialogViewModel? dialog = null;
        TForm? form = null;
        form = make(() =>
        {
            if (form?.CanSubmit == true)
            {
                dialog?.Close(DialogViewModel.Confirmed);
            }
        }, DefaultLocation());
        dialog = new DialogViewModel(title) { Subtitle = subtitle, Body = form, Command = form.Command, Width = width };
        form.PropertyChanged += (_, _) =>
        {
            dialog.Command = form.Command;
            dialog.RefreshButtons();
        };
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton(action, DialogViewModel.Confirmed, DialogButtonKind.Primary, () => form.CanSubmit);
        return (dialog, form);
    }

    private void Finish(OperationOutcome outcome)
    {
        _repository.SyncRecents();
        _state.Show(outcome);
    }

    private void OnBusyChanged(object? sender, EventArgs e)
    {
        ShowCloneDialogCommand.RaiseCanExecuteChanged();
        ShowNewDialogCommand.RaiseCanExecuteChanged();
        Raise(nameof(Hint));
    }

    protected override void OnDisposed() => _state.IsBusyChanged -= OnBusyChanged;
}
