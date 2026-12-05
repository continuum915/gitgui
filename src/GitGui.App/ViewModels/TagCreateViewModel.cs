using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.Sessions;
using GitGui.Application.Tags;

namespace GitGui.App.ViewModels;

/// <summary>The commit a new tag goes on: its full id, short id and subject (for the dialog's title and subtitle).</summary>
public sealed record TagTarget(string CommitId, string ShortId, string Subject);

/// <summary>
/// The body of "Create tag at a1b2c3d4": the name, an optional message (a message makes it annotated), and the live command.
/// The name is checked as the user types; Git and the workflow still decide when creating.
/// </summary>
public sealed partial class TagCreateForm : ObservableObject
{
    private readonly IReadOnlyCollection<string> _taken;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewName), nameof(Problem), nameof(HasProblem), nameof(CanCreate), nameof(Command))]
    private string _name = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnnotated), nameof(Kind), nameof(Command))]
    private string _message = string.Empty;

    /// <summary>Push to origin after creating (<c>git push origin refs/tags/&lt;name&gt;</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Command))]
    private bool _pushAfter;

    /// <param name="taken">The existing tags' names, for the "already exists" check.</param>
    /// <param name="submit">Enter in the name box creates, when the name allows it.</param>
    public TagCreateForm(TagTarget target, IReadOnlyCollection<string> taken, Action submit)
    {
        Target = target;
        _taken = taken;
        SubmitCommand = new RelayCommand(() =>
        {
            if (CanCreate)
            {
                submit();
            }
        });
    }

    public TagTarget Target { get; }

    public string NewName => Name.Trim();

    /// <summary>The message, or null for a lightweight tag.</summary>
    public string? NewMessage => string.IsNullOrWhiteSpace(Message) ? null : Message.Trim();

    public bool IsAnnotated => NewMessage is not null;

    /// <summary>What the tag will be, under the message box.</summary>
    public string Kind => IsAnnotated
        ? "Annotated tag: it keeps the message, your name and the date."
        : "Lightweight tag: just a name for the commit. Add a message to make an annotated tag.";

    public IRelayCommand SubmitCommand { get; }

    /// <summary>Why the typed name cannot be used, or null (an empty name only disables Create tag).</summary>
    public string? Problem => NewName switch
    {
        "" => null,
        var name when !BranchNames.LooksValid(name) => TagNames.Invalid(name),
        var name when _taken.Contains(name) => $"A tag named '{name}' already exists. Choose another name.",
        _ => null
    };

    public bool HasProblem => Problem is not null;

    public bool CanCreate => NewName.Length > 0 && Problem is null;

    public string Command
    {
        get
        {
            var name = NewName.Length > 0 ? NewName : "<name>";
            var create = NewMessage is { } message
                ? $"git tag -a {name} -m \"{message.Replace("\"", "\\\"", StringComparison.Ordinal)}\" {Target.ShortId}"
                : $"git tag {name} {Target.ShortId}";
            return PushAfter ? $"{create}\ngit push origin refs/tags/{name}" : create;
        }
    }
}

/// <summary>A tag was created: its name, and whether the dialog asked to push it.</summary>
public sealed record TagCreated(string Name, bool Push);

/// <summary>
/// Create tag… from a History commit, the commit detail header, the palette (HEAD) and the Repository menu. Opens the dialog,
/// runs the create, toasts the outcome and raises <see cref="Created"/> so the tag list reads again.
/// </summary>
public sealed class TagCreateViewModel : ViewModelBase
{
    private readonly ITagWorkflow _workflow;
    private readonly IRepositorySessionService _sessions;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private readonly Func<IReadOnlyList<string>> _taken;

    /// <param name="taken">The names of the tags the list shows, for the dialog's "already exists" check.</param>
    public TagCreateViewModel(ITagWorkflow workflow, IRepositorySessionService sessions, OperationStateViewModel state, OverlayViewModel overlay, Func<IReadOnlyList<string>> taken)
    {
        _workflow = workflow;
        _sessions = sessions;
        _state = state;
        _overlay = overlay;
        _taken = taken;
        ShowCommand = new AsyncActionCommand(target => ShowAsync(target as TagTarget ?? Head()), state.Report, target => Hint is null && (target is TagTarget || Head() is not null));
        _sessions.SnapshotChanged += OnSnapshotChanged;
        _state.IsBusyChanged += OnChanged;
    }

    /// <summary>Raised after a tag was created; the tag list reads again and pushes it when asked.</summary>
    public event EventHandler<TagCreated>? Created;

    /// <summary>Opens the dialog. Parameter: a <see cref="TagTarget"/>, or null for HEAD.</summary>
    public AsyncActionCommand ShowCommand { get; }

    /// <summary>Why no tag can be created right now (no repository, busy, stale), or null.</summary>
    public string? Hint => RemoteAvailability.Reason(_sessions.Current, _state.IsBusy);

    /// <summary>The dialog for <paramref name="target"/>; confirming closes it with <see cref="DialogViewModel.Confirmed"/>.</summary>
    public static (DialogViewModel Dialog, TagCreateForm Form) Dialog(TagTarget target, IReadOnlyCollection<string> taken)
    {
        DialogViewModel? dialog = null;
        var form = new TagCreateForm(target, taken, () => dialog?.Close(DialogViewModel.Confirmed));
        dialog = new DialogViewModel($"Create tag at {target.ShortId}", DialogTone.Info)
        {
            Subtitle = target.Subject,
            Body = form,
            Command = form.Command
        };
        form.PropertyChanged += (_, _) =>
        {
            dialog.Command = form.Command;
            dialog.RefreshButtons();
        };
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Create tag", DialogViewModel.Confirmed, DialogButtonKind.Primary, () => form.CanCreate);
        return (dialog, form);
    }

    // HEAD of the open repository, or null when there is no commit yet.
    private TagTarget? Head() =>
        _sessions.Current?.Status.Branch is { HeadId: { Length: > 0 } id } branch
            ? new TagTarget(id, id.Length <= 8 ? id : id[..8], branch.IsDetached ? "HEAD (detached)" : $"HEAD of {branch.Head}")
            : null;

    private async Task ShowAsync(TagTarget? target)
    {
        if (target is null || _sessions.Current is not { } snapshot)
        {
            return;
        }

        var (dialog, form) = Dialog(target, _taken().ToHashSet(StringComparer.Ordinal));
        if (await _overlay.ShowAsync(dialog) != DialogViewModel.Confirmed)
        {
            return;
        }

        var outcome = await _workflow.CreateAsync(new TagCreateRequest(snapshot.Session.Id, snapshot.Revision, form.NewName, form.NewMessage, target.CommitId));
        _state.Show(outcome);
        if (outcome.IsSuccess)
        {
            Created?.Invoke(this, new TagCreated(form.NewName, form.PushAfter));
        }
    }

    private void OnSnapshotChanged(object? sender, RepositorySnapshot? snapshot) => OnChanged(sender, EventArgs.Empty);

    private void OnChanged(object? sender, EventArgs e) =>
        RunOnUiContext(() =>
        {
            ShowCommand.RaiseCanExecuteChanged();
            Raise(nameof(Hint));
        });

    protected override void OnDisposed()
    {
        _sessions.SnapshotChanged -= OnSnapshotChanged;
        _state.IsBusyChanged -= OnChanged;
    }
}
