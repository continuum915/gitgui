using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>One "Start at" choice: the commit itself, or a tag or remote branch on its row.</summary>
public sealed partial class BranchStartChoice : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public BranchStartChoice(BranchStart start, string text)
    {
        Start = start;
        Text = text;
    }

    public BranchStart Start { get; }

    /// <summary>"a1b2c3d4 (this commit)", "v1.2", "origin/x".</summary>
    public string Text { get; }
}

/// <summary>
/// The body of "Create branch at a1b2c3d4": the name, where it starts
/// (only when the row has tags or remote branches), Track for a remote start, Switch to it, and the live command. Git
/// (check-ref-format) and the workflow still decide when creating.
/// </summary>
public sealed partial class BranchCreateAtForm : ObservableObject
{
    private readonly IReadOnlyCollection<string> _taken;
    private string _suggested = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewName), nameof(Problem), nameof(HasProblem), nameof(CanCreate), nameof(Command))]
    private string _name = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tracks), nameof(Command))]
    private bool _track = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Command))]
    private bool _switchToIt = true;

    /// <param name="commit">The History row's commit, with its refs.</param>
    /// <param name="taken">The local branches' names, for the "already exists" check.</param>
    /// <param name="submit">Enter in the name box creates, when the name allows it.</param>
    public BranchCreateAtForm(GitCommitSummary commit, IReadOnlyCollection<string> taken, Action submit)
    {
        Commit = commit;
        _taken = taken;
        Starts = BranchStart.For(commit).Select((start, index) => new BranchStartChoice(start, index == 0 ? $"{start.Label} (this commit)" : start.Label)).ToArray();
        Starts[0].IsSelected = true;
        foreach (var choice in Starts)
        {
            choice.PropertyChanged += OnStartChanged;
        }

        SubmitCommand = new RelayCommand(() =>
        {
            if (CanCreate)
            {
                submit();
            }
        });
    }

    public GitCommitSummary Commit { get; }

    public IReadOnlyList<BranchStartChoice> Starts { get; }

    /// <summary>Start at is shown only when the row has a tag or remote branch to start from.</summary>
    public bool HasStarts => Starts.Count > 1;

    public BranchStart Start => (Starts.FirstOrDefault(choice => choice.IsSelected) ?? Starts[0]).Start;

    public bool IsRemoteStart => Start.IsRemote;

    public string TrackLabel => $"Track {Start.Label}";

    /// <summary>Track is ticked and applies: only a remote start can be tracked.</summary>
    public bool Tracks => Track && IsRemoteStart;

    public string NewName => Name.Trim();

    public IRelayCommand SubmitCommand { get; }

    /// <summary>Why the typed name cannot be used, or null (an empty name only disables Create branch).</summary>
    public string? Problem => NewName switch
    {
        "" => null,
        var name when !BranchNames.LooksValid(name) => $"'{name}' is not a valid branch name. Avoid spaces, '~', '^', ':', '?', '*', '[', '..', a leading '-', and a trailing '.' or '.lock'.",
        var name when _taken.Contains(name) => $"A branch named '{name}' already exists. Choose another name.",
        _ => null
    };

    public bool HasProblem => Problem is not null;

    public bool CanCreate => NewName.Length > 0 && Problem is null;

    public string Command => Start.Command(NewName.Length > 0 ? NewName : "<name>", Tracks, SwitchToIt);

    private void OnStartChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not BranchStartChoice { IsSelected: true } choice)
        {
            return;
        }

        // The name follows the remote branch's short name until the user types one of their own.
        if (NewName.Length == 0 || NewName == _suggested)
        {
            _suggested = choice.Start.ShortName;
            Name = _suggested;
        }

        OnPropertyChanged(nameof(Start));
        OnPropertyChanged(nameof(IsRemoteStart));
        OnPropertyChanged(nameof(TrackLabel));
        OnPropertyChanged(nameof(Tracks));
        OnPropertyChanged(nameof(Command));
    }
}
