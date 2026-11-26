using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.Application.Branches;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Body of the delete dialog: first the loading state while the
/// commits only this branch has are read, then nothing (the plain <c>-d</c> dialog) or the force form, which lists the
/// commits that become unreachable. <see cref="Forced"/>: opened from "Delete anyway…", so it is the force form whatever
/// the read says.
/// </summary>
public sealed class BranchDeleteForm : ObservableObject
{
    private static readonly string[] Derived = [nameof(IsLoading), nameof(Read), nameof(IsForce), nameof(LossCallout), nameof(Commits), nameof(HasCommits), nameof(More), nameof(HasBody)];

    public BranchDeleteForm(GitBranch branch, bool forced = false)
    {
        Branch = branch;
        Forced = forced;
    }

    public GitBranch Branch { get; }

    public string Name => Branch.Name;

    public bool Forced { get; }

    public bool IsLoading { get; private set; } = true;

    /// <summary>The read, once it finished (its loss, or why it could not be read).</summary>
    public BranchLossRead? Read { get; private set; }

    public GitBranchLoss? Loss => Read?.Loss;

    /// <summary>The force form: <c>git branch -D</c> and the commits it leaves unreachable.</summary>
    public bool IsForce => !IsLoading && (Forced || Loss is { IsNone: false });

    public string LoadingLine => $"Checking which commits only {Name} has…";

    public Callout? LossCallout => IsForce ? new Callout(CalloutKind.Danger, BranchDeleteText.LossLine(Name, Loss)) : null;

    public IReadOnlyList<GitCommitSummary> Commits => IsForce && Loss is { } loss ? loss.Sample : [];

    public bool HasCommits => Commits.Count > 0;

    /// <summary>"and 12 more" after the listed commits, or null.</summary>
    public string? More => IsForce && Loss is { More: > 0 } loss ? $"and {loss.More} more" : null;

    /// <summary>The plain dialog has no body of its own (its callouts say it all).</summary>
    public bool HasBody => IsLoading || IsForce;

    /// <summary>Ends the loading state with the read's result.</summary>
    public void Finish(BranchLossRead read)
    {
        (Read, IsLoading) = (read, false);
        foreach (var name in Derived)
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>The delete as the user confirmed it: the branch, the tip they saw, and plain or forced.</summary>
    public DeleteBranchRequest Request(Guid sessionId, int revision) => new(sessionId, revision, Name, Branch.TipId, IsForce);
}
