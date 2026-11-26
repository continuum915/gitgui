using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.Application.Remote;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>One commit on the remote that the force push removes.</summary>
public sealed record OverwrittenRow(string ShortId, string Subject, string Author, string Age);

/// <summary>
/// Body of the force push dialog: the commits it replaces on the remote, a way to fetch and
/// check again, and the plain-force checkbox, which turns the dialog to Danger. The checkbox is never remembered.
/// </summary>
public sealed partial class ForcePushForm : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Command))]
    private bool _plain;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Rows), nameof(HasRows), nameof(More), nameof(HasMore), nameof(Header), nameof(Command))]
    private ForcePushPlan _plan;

    [ObservableProperty]
    private bool _isChecking;

    public ForcePushForm(ForcePushPlan plan)
    {
        _plan = plan;
    }

    /// <summary>Set by the dialog: fetches, rereads the plan and updates the lease (the "Fetch and check again" link).</summary>
    public CommunityToolkit.Mvvm.Input.IAsyncRelayCommand? CheckAgainCommand { get; set; }

    public IReadOnlyList<OverwrittenRow> Rows => Plan.Overwritten
        .Select(commit => new OverwrittenRow(commit.Id[..Math.Min(7, commit.Id.Length)], commit.Subject, commit.AuthorName, RelativeAge.Short(commit.AuthorDate, DateTimeOffset.Now)))
        .ToList();

    public bool HasRows => Plan.Overwritten.Count > 0;

    public bool HasMore => Plan.OverwrittenCount > Plan.Overwritten.Count;

    public string More => HasMore ? $"and {Plan.OverwrittenCount - Plan.Overwritten.Count} more" : string.Empty;

    public string Header => Plan.OverwrittenCount switch
    {
        0 => $"Nothing on {Plan.RemoteBranch} is lost: your branch already has all of it.",
        1 => $"This commit on {Plan.RemoteBranch} will be removed from the remote:",
        var count => $"These {count} commits on {Plan.RemoteBranch} will be removed from the remote:"
    };

    /// <summary>Under plain force the list may be incomplete: commits pushed since the last fetch are lost unseen.</summary>
    public static string PlainWarning => "Commits pushed by others since your last fetch will be lost without being shown here.";

    public GitForcePush Push => Plan.Push(Plain);

    public string Command => "git " + string.Join(' ', Push.Arguments());
}
