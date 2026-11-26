using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;

namespace GitGui.App.ViewModels;

/// <summary>
/// Body of the "Open repository" dialog: a path box (pending input; Enter opens) and Browse. The path is only
/// validated when the dialog's owner opens it.
/// </summary>
public sealed partial class OpenRepositoryForm : ObservableObject
{
    private readonly Action _submit;

    [ObservableProperty]
    private string _path;

    public OpenRepositoryForm(string path, Action submit, Action<Exception> report)
    {
        _path = path;
        _submit = submit;
        SubmitCommand = new RelayCommand(submit);
        BrowseCommand = new AsyncActionCommand(pick => BrowseAsync(pick as Func<Task<string?>>), report);
    }

    public IRelayCommand SubmitCommand { get; }

    /// <summary>Takes the view's folder picker; a chosen folder is opened at once, and picker failures are reported.</summary>
    public AsyncActionCommand BrowseCommand { get; }

    private async Task BrowseAsync(Func<Task<string?>>? pick)
    {
        if (pick is not null && await pick() is { Length: > 0 } chosen)
        {
            Path = chosen;
            _submit();
        }
    }
}
