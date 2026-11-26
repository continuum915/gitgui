using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GitGui.App.ViewModels;

/// <summary>
/// Body of the "Stash changes" dialog: an optional message (blank keeps Git's "WIP on &lt;branch&gt;") and whether
/// untracked files go into the stash (on by default). <see cref="Command"/> follows both.
/// </summary>
public sealed partial class StashSaveForm : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Command))]
    private string _message = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Command))]
    private bool _includeUntracked = true;

    public StashSaveForm(string? branch, int untrackedCount, Action submit)
    {
        Placeholder = $"WIP on {branch ?? "(no branch)"}";
        UntrackedNote = untrackedCount switch
        {
            0 => "There are no untracked files right now.",
            1 => "1 untracked file. Left out, it stays in the working tree.",
            _ => $"{untrackedCount} untracked files. Left out, they stay in the working tree."
        };
        SubmitCommand = new RelayCommand(submit);
    }

    public string Placeholder { get; }

    public string UntrackedNote { get; }

    /// <summary>Enter in the message box stashes.</summary>
    public IRelayCommand SubmitCommand { get; }

    /// <summary>The exact command that runs, for the dialog's preview.</summary>
    public string Command
    {
        get
        {
            var command = IncludeUntracked ? "git stash push --include-untracked" : "git stash push";
            return string.IsNullOrWhiteSpace(Message) ? command : $"{command} -m \"{Message.Trim().Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
        }
    }
}
