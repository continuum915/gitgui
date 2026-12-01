using CommunityToolkit.Mvvm.ComponentModel;

namespace GitGui.App.ViewModels;

/// <summary>
/// Body of the "Discard all changes?" dialog: whether untracked files are deleted too (off by default, so files Git
/// has never seen are not lost by surprise). <see cref="Command"/> follows the tick.
/// </summary>
public sealed partial class DiscardAllForm : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Command))]
    private bool _includeUntracked;

    public DiscardAllForm(int untrackedCount)
    {
        UntrackedCount = untrackedCount;
        HasUntracked = untrackedCount > 0;
        Label = untrackedCount == 1 ? "Also delete the 1 untracked file" : $"Also delete the {untrackedCount} untracked files";
    }

    public int UntrackedCount { get; }

    public bool HasUntracked { get; }

    public string Label { get; }

    public string Note => "Left unticked, they stay as they are. Ticked, they are deleted and go into the backup; ignored files always stay.";

    /// <summary>The exact commands that run after the backup, for the dialog's preview.</summary>
    public string Command => IncludeUntracked ? "git reset --hard HEAD\ngit clean -fd" : "git reset --hard HEAD";
}
