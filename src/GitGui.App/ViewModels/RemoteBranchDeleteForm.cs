using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.Application.Branches;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Body of the "Delete origin/feature/x?" dialog: first the loading state while the commits
/// only that remote branch has are read, then the loss line and up to ten of them, as the force delete dialog shows them.
/// </summary>
public sealed class RemoteBranchDeleteForm : ObservableObject
{
    private static readonly string[] Derived = [nameof(IsLoading), nameof(Read), nameof(LossCallout), nameof(Commits), nameof(HasCommits), nameof(More)];

    public RemoteBranchDeleteForm(GitBranch branch) => Branch = branch;

    /// <summary>The remote-tracking branch as last fetched; its tip is the delete's lease.</summary>
    public GitBranch Branch { get; }

    public string Remote => Branch.Remote ?? string.Empty;

    /// <summary>The branch's name on the remote: "feature/x".</summary>
    public string Name => Branch.ShortName;

    /// <summary>"origin/feature/x".</summary>
    public string FullName => Branch.Name;

    public bool IsLoading { get; private set; } = true;

    /// <summary>The read, once it finished.</summary>
    public RemoteBranchDeleteRead? Read { get; private set; }

    public GitBranchLoss? Loss => Read?.Loss;

    public string LoadingLine => $"Checking which commits only {FullName} has…";

    public Callout? LossCallout => IsLoading ? null : new Callout(CalloutKind.Danger, RemoteBranchDeleteText.LossLine(this));

    public IReadOnlyList<GitCommitSummary> Commits => Loss?.Sample ?? [];

    public bool HasCommits => Commits.Count > 0;

    /// <summary>"and 12 more" after the listed commits, or null.</summary>
    public string? More => Loss is { More: > 0 } loss ? $"and {loss.More} more" : null;

    /// <summary>Ends the loading state with the read's result.</summary>
    public void Finish(RemoteBranchDeleteRead read)
    {
        (Read, IsLoading) = (read, false);
        foreach (var name in Derived)
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>The delete as the user confirmed it: the remote, the name there and the tip they saw (the lease).</summary>
    public RemoteBranchDeleteRequest Request(Guid sessionId, int revision, IProgress<GitProgress>? progress) =>
        new(sessionId, revision, Remote, Name, Branch.TipId) { Progress = progress };
}
