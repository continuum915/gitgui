using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The part of the Clone and New repository dialogs that picks the folder: Location (with Browse) and Folder name. The
/// target is checked as you type, so the dialog's button is only enabled when a repository can go there.
/// </summary>
public abstract partial class CreateTargetForm : ObservableObject
{
    private readonly Func<string, string, CreateTarget> _inspect;

    [ObservableProperty]
    private string _location;

    [ObservableProperty]
    private string _folderName = string.Empty;

    protected CreateTargetForm(string location, Func<string, string, CreateTarget> inspect, Action submit, Action<Exception> report)
    {
        _location = location;
        _inspect = inspect;
        Target = inspect(location, string.Empty);
        SubmitCommand = new RelayCommand(submit, () => CanSubmit);
        BrowseCommand = new AsyncActionCommand(pick => BrowseAsync(pick as Func<Task<string?>>), report);
    }

    /// <summary>Enter in a box confirms, when it can.</summary>
    public IRelayCommand SubmitCommand { get; }

    /// <summary>Takes the view's folder picker and puts the chosen folder in Location.</summary>
    public AsyncActionCommand BrowseCommand { get; }

    public CreateTarget Target { get; private set; }

    public virtual bool CanSubmit => Target.IsUsable;

    /// <summary>Why the dialog's button is disabled, once there is something to complain about.</summary>
    public virtual string? Problem => FolderName.Trim().Length > 0 ? Target.Problem : null;

    public bool HasProblem => Problem is not null;

    /// <summary>The Git command the dialog shows.</summary>
    public abstract string Command { get; }

    /// <summary>The user typed in Folder name (not the form filling it in).</summary>
    protected virtual void OnFolderNameTyped(string value)
    {
    }

    protected bool IsFillingName { get; set; }

    partial void OnFolderNameChanged(string value)
    {
        if (!IsFillingName)
        {
            OnFolderNameTyped(value);
        }

        Update();
    }

    partial void OnLocationChanged(string value) => Update();

    protected void Update()
    {
        Target = _inspect(Location, FolderName);
        OnPropertyChanged(nameof(Target));
        OnPropertyChanged(nameof(CanSubmit));
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(HasProblem));
        OnPropertyChanged(nameof(Command));
        SubmitCommand?.NotifyCanExecuteChanged();
    }

    private async Task BrowseAsync(Func<Task<string?>>? pick)
    {
        if (pick is not null && await pick() is { Length: > 0 } chosen)
        {
            Location = chosen;
        }
    }
}

/// <summary>Body of the "New repository" dialog: where the empty repository goes (the same pair as Clone).</summary>
public sealed class NewRepositoryForm(string location, Func<string, string, CreateTarget> inspect, Action submit, Action<Exception> report)
    : CreateTargetForm(location, inspect, submit, report)
{
    public const string InitialBranch = "main";

    public override string Command => $"git init -b {InitialBranch} -- {Target.Path}";
}
