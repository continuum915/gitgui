using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>One action in the plan editor's picker: what it does, and the key that sets it (P, R, S, F, E, D).</summary>
public sealed record RebaseActionChoice(RebaseAction Action, string Label, string Key, string Description)
{
    public static IReadOnlyList<RebaseActionChoice> All { get; } =
    [
        new(RebaseAction.Pick, "Pick", "P", "Keep the commit as it is"),
        new(RebaseAction.Reword, "Reword", "R", "Keep the changes, with a new message"),
        new(RebaseAction.Squash, "Squash", "S", "Fold into the commit above, combining the messages"),
        new(RebaseAction.Fixup, "Fixup", "F", "Fold into the commit above, keeping its message"),
        new(RebaseAction.Edit, "Edit", "E", "Stop after this commit so you can change its files"),
        new(RebaseAction.Drop, "Drop", "D", "Leave the commit out")
    ];

    public static RebaseActionChoice For(RebaseAction action) => All.First(choice => choice.Action == action);

    public override string ToString() => Label;
}

/// <summary>
/// One commit in the plan editor. <see cref="Message"/> is the message this row ends up with when it heads a group that
/// needs one (reworded, or with squash rows folded in); it is prefilled until the user edits it.
/// </summary>
public sealed partial class RebasePlanRowViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Choice), nameof(IsDropped), nameof(Tooltip))]
    private RebaseAction _action;

    [ObservableProperty]
    private bool _isFolded;

    [ObservableProperty]
    private bool _isSelected;

    public RebasePlanRowViewModel(RebaseRangeCommit commit, DateTimeOffset now, RebaseAction action = RebaseAction.Pick)
    {
        Commit = commit;
        _action = action;
        Message = commit.Message;
        Age = RelativeAge.Short(commit.Date, now);
    }

    public RebaseRangeCommit Commit { get; }

    public string ShortId => Commit.ShortId;

    public string Subject => Commit.Subject;

    public string Author => Commit.Author;

    public string Age { get; }

    public bool IsPushed => Commit.Pushed;

    public bool IsDropped => Action == RebaseAction.Drop;

    /// <summary>The picker's value; setting it sets <see cref="Action"/>.</summary>
    public RebaseActionChoice Choice
    {
        get => RebaseActionChoice.For(Action);
        set
        {
            if (value is not null)
            {
                Action = value.Action;
            }
        }
    }

    public IReadOnlyList<RebaseActionChoice> Choices => RebaseActionChoice.All;

    public string Tooltip => $"{ShortId} {Subject}\n{RebaseActionChoice.For(Action).Description}" + (IsPushed ? "\nAlready on the upstream" : string.Empty);

    /// <summary>The group message (see the class summary).</summary>
    public string Message { get; set; }

    /// <summary>The user typed <see cref="Message"/>; it is no longer prefilled.</summary>
    public bool MessageEdited { get; set; }
}
