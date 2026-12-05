using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.App.Commands;
using GitGui.Application.Sessions;
using GitGui.Application.Tags;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The body of "Delete tag v1.0": Delete here, Delete on origin (offered once origin says it has the tag), what origin said,
/// and the live commands. Deleting on origin is the dangerous part: it affects everyone who fetches.
/// </summary>
public sealed partial class TagDeleteForm : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDelete), nameof(Command))]
    private bool _here = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDelete), nameof(Command), nameof(DeletesOnRemote))]
    private bool _onRemote;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeleteOnRemote), nameof(OnRemoteLabel), nameof(DeletesOnRemote), nameof(CanDelete), nameof(Command))]
    private TagRemoteCheck? _check;

    public TagDeleteForm(string name)
    {
        Name = name;
    }

    public string Name { get; }

    /// <summary>The remote it would be deleted on, once known.</summary>
    public string? Remote => Check?.Remote;

    /// <summary>Delete on origin can be ticked: origin answered that it has the tag.</summary>
    public bool CanDeleteOnRemote => Check is { HasTag: true, Remote: not null };

    public bool IsChecking => Check is null;

    public string OnRemoteLabel => $"Delete on {Remote ?? "origin"}";

    /// <summary>What origin said: "Checking origin…", "v1.0 is on origin.", or why it can't be deleted there.</summary>
    public string RemoteText => Check switch
    {
        null => "Checking origin…",
        { HasTag: true } check => $"{Name} is on {check.Remote}.",
        { Problem: { } problem } => problem,
        _ => string.Empty
    };

    /// <summary>The remote delete is ticked and possible.</summary>
    public bool DeletesOnRemote => OnRemote && CanDeleteOnRemote;

    public bool CanDelete => Here || DeletesOnRemote;

    public string Command => string.Join("\n", new[]
    {
        DeletesOnRemote ? $"git push --delete {Remote} refs/tags/{Name}" : null,
        Here ? $"git tag -d {Name}" : null
    }.Where(line => line is not null));

    partial void OnCheckChanged(TagRemoteCheck? value)
    {
        OnPropertyChanged(nameof(RemoteText));
        OnPropertyChanged(nameof(IsChecking));
        OnPropertyChanged(nameof(Remote));
    }
}

/// <summary>
/// Delete tag… on a tag row: the dialog asks origin whether it has the tag while it is open (a network call, cancelled when
/// the dialog closes), then deletes on origin and/or here. Raises <see cref="Deleted"/> so the list reads again.
/// </summary>
public sealed class TagDeleteViewModel : ViewModelBase
{
    private const string Danger = "Deleting on origin removes the tag for everyone who fetches from it.";

    private readonly ITagWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;

    public TagDeleteViewModel(ITagWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        DeleteCommand = new AsyncActionCommand(row => ShowAsync((row as SidebarTagRow)?.Name ?? row as string), state.Report, row => Hint is null && (row is SidebarTagRow or string));
        _state.IsBusyChanged += OnBusyChanged;
    }

    /// <summary>Raised after a delete (here, on the remote, or both).</summary>
    public event EventHandler? Deleted;

    /// <summary>Parameter: a <see cref="SidebarTagRow"/> or a tag name.</summary>
    public AsyncActionCommand DeleteCommand { get; }

    public string? Hint => RemoteAvailability.Reason(_sessions.Current, _state.IsBusy);

    /// <summary>The dialog for <paramref name="name"/>; confirming closes it with <see cref="DialogViewModel.Confirmed"/>.</summary>
    public static (DialogViewModel Dialog, TagDeleteForm Form) Dialog(string name)
    {
        var form = new TagDeleteForm(name);
        var dialog = new DialogViewModel($"Delete tag {name}", DialogTone.Danger)
        {
            Subtitle = "Choose where to delete it. Commits are never deleted, only the tag's name.",
            Body = form,
            Command = form.Command
        };
        form.PropertyChanged += (_, _) =>
        {
            dialog.Command = form.Command;
            var warned = dialog.Callouts.FirstOrDefault(callout => callout.Text == Danger);
            if (form.DeletesOnRemote && warned is null)
            {
                dialog.Callouts.Add(new Callout(CalloutKind.Danger, Danger));
            }
            else if (!form.DeletesOnRemote && warned is not null)
            {
                dialog.Callouts.Remove(warned);
            }

            dialog.RefreshButtons();
        };
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Delete tag", DialogViewModel.Confirmed, DialogButtonKind.Danger, () => form.CanDelete);
        return (dialog, form);
    }

    private async Task ShowAsync(string? name)
    {
        if (name is null || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var (dialog, form) = Dialog(name);
        using var checking = new CancellationTokenSource();
        var shown = _overlay.ShowAsync(dialog);
        _ = CheckAsync(form, checking.Token);
        var result = await shown;
        await checking.CancelAsync();
        if (result != DialogViewModel.Confirmed)
        {
            return;
        }

        var progress = new Progress<GitProgress>(report => _state.Progress = report);
        var request = new TagDeleteRequest(snapshot.Session.Id, snapshot.Revision, name, form.Here, form.DeletesOnRemote ? form.Remote : null) { Progress = progress };
        var outcome = await _workflow.DeleteAsync(request);
        _state.Show(outcome);
        if (outcome.IsSuccess)
        {
            Deleted?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task CheckAsync(TagDeleteForm form, CancellationToken token)
    {
        try
        {
            var check = await _workflow.CheckRemoteAsync(form.Name, token);
            RunOnUiContext(() => form.Check = check);
        }
        catch (OperationCanceledException)
        {
            // The dialog closed first.
        }
    }

    private void OnBusyChanged(object? sender, EventArgs e) =>
        RunOnUiContext(() =>
        {
            DeleteCommand.RaiseCanExecuteChanged();
            Raise(nameof(Hint));
        });

    protected override void OnDisposed() => _state.IsBusyChanged -= OnBusyChanged;
}
