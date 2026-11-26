namespace GitGui.Domain.Git;

/// <summary>
/// Where a branch created at a History commit starts:
/// the commit itself, or a tag or remote branch on that commit's row. <paramref name="Revision"/> is what Git is given (the
/// full commit id, or the full ref, so a local branch named like a tag or remote branch cannot win); <paramref name="Label"/>
/// is what the dialog shows ("a1b2c3d4", "v1.2", "origin/x"). Only a remote start can be tracked.
/// </summary>
public sealed record BranchStart(string Revision, string Label, bool IsRemote)
{
    public static BranchStart Commit(string id) => new(id, id.Length <= 8 ? id : id[..8], false);

    public static BranchStart Tag(string name) => new($"refs/tags/{name}", name, false);

    public static BranchStart Remote(string name) => new($"refs/remotes/{name}", name, true);

    /// <summary>A tag or remote branch, which can be deleted or move; a commit id cannot.</summary>
    public bool IsRef => Revision.StartsWith("refs/", StringComparison.Ordinal);

    /// <summary>The remote branch's name without its remote ("feature/x" for "origin/feature/x"); empty for other starts.</summary>
    public string ShortName => IsRemote && Label.IndexOf('/', StringComparison.Ordinal) is var slash and >= 0 ? Label[(slash + 1)..] : string.Empty;

    /// <summary>
    /// The starts a History row offers: the commit first, then its tags, then its remote branches. Local branches on the row
    /// are left out: they are the same commit, and starting from one would only invite tracking it.
    /// </summary>
    public static IReadOnlyList<BranchStart> For(GitCommitSummary commit) =>
    [
        Commit(commit.Id),
        .. commit.Refs.Where(item => item.Kind == GitRefKind.Tag).Select(item => Tag(item.Name)),
        .. commit.Refs.Where(item => item.Kind == GitRefKind.RemoteBranch).Select(item => Remote(item.Name))
    ];

    /// <summary>
    /// The readable command the dialog shows: <c>git switch --create y --no-track a1b2c3d4</c> or
    /// <c>git branch --no-track -- y v1.2</c>. It always says <c>--track</c> or <c>--no-track</c>, so Git's
    /// <c>branch.autoSetupMerge</c> never decides; <c>--track</c> only for a remote start.
    /// </summary>
    public string Command(string name, bool track, bool switchToIt)
    {
        var flag = track && IsRemote ? "--track" : "--no-track";
        return switchToIt ? $"git switch --create {name} {flag} {Label}" : $"git branch {flag} -- {name} {Label}";
    }
}
