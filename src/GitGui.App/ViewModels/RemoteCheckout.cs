using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// What choosing a remote branch does: create the local branch <see cref="LocalName"/> that tracks
/// it, switch to the local branch that already tracks it (<see cref="TrackedBy"/>), or ask for another name because a
/// local branch already has that one (<see cref="Taken"/>).
/// </summary>
public sealed record RemoteCheckoutTarget(GitBranch Remote, string LocalName, string? TrackedBy, GitBranch? Taken)
{
    public static RemoteCheckoutTarget For(GitBranch remote, IEnumerable<GitBranch> branches)
    {
        var locals = branches.Where(branch => !branch.IsRemote).ToArray();
        if (locals.FirstOrDefault(branch => branch.Upstream == remote.Name) is { } tracking)
        {
            return new(remote, tracking.Name, tracking.Name, null);
        }

        return new(remote, remote.ShortName, null, locals.FirstOrDefault(branch => branch.Name == remote.ShortName));
    }

    /// <summary>The dim text beside the row.</summary>
    public string Hint => TrackedBy is { } local ? $"switches to {local}"
        : Taken is not null ? $"{LocalName} exists · choose a name"
        : $"→ {LocalName}";

    /// <summary>The name offered when <see cref="LocalName"/> is taken: "feature/limits-origin".</summary>
    public string SuggestedName => $"{LocalName}-{(Remote.Remote ?? "remote").Replace('/', '-')}";

    public string Command(string localName) => $"git switch --create {localName} --track {Remote.Name}";
}

/// <summary>Body of the "Check out &lt;remote branch&gt;" dialog when the obvious local name is taken: the name to use instead.</summary>
public sealed partial class RemoteCheckoutForm : ObservableObject
{
    [ObservableProperty]
    private string _name;

    public RemoteCheckoutForm(string name, Action submit)
    {
        _name = name;
        SubmitCommand = new RelayCommand(submit);
    }

    /// <summary>Enter in the name box checks out.</summary>
    public IRelayCommand SubmitCommand { get; }
}
