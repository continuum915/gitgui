namespace GitGui.Domain.Git;

/// <summary>Rebase HEAD onto <paramref name="OntoRef"/> (a full ref such as <c>refs/heads/main</c>).</summary>
public sealed record RebaseRequest(string OntoRef, bool AutoStash);

public enum RebasePreviewKind
{
    /// <summary>The onto branch is already in HEAD; there is nothing to rebase.</summary>
    UpToDate,

    /// <summary>HEAD is an ancestor of the onto branch, so the rebase just moves the branch forward.</summary>
    FastForward,

    /// <summary>Commits are replayed, and the simulated replay found no conflicts.</summary>
    Replay,

    /// <summary>The simulated replay stops with conflicts at <see cref="RebasePreview.StopsAt"/>.</summary>
    Conflicts,

    /// <summary>Commits are replayed, but conflicts could not be predicted (<see cref="RebasePreview.UnknownReason"/>).</summary>
    Unknown
}

/// <summary>One commit a rebase replays.</summary>
public sealed record RebaseCommit(string Id, string Subject)
{
    public string ShortId => Id.Length > 7 ? Id[..7] : Id;
}

/// <summary>The commits HEAD and the onto branch pointed at, so a later rebase can tell whether either moved.</summary>
public sealed record RebaseCommits(string HeadId, string OntoId);

/// <summary>Where the simulated replay stopped: <see cref="Step"/> is 1-based among the replayed commits.</summary>
public sealed record RebaseStop(int Step, RebaseCommit Commit, IReadOnlyList<string> Paths);

/// <summary>
/// What a rebase would do, read without moving any ref. <see cref="Commits"/> are the commits replayed, in order;
/// <see cref="Dropped"/> are already in the onto branch (patch-equivalent) and <see cref="Flattened"/> are merge commits
/// left out. <see cref="Pushed"/> of the replayed commits are already on <see cref="Upstream"/>. <see cref="OntoArgument"/>
/// is how the rebase names the onto branch (see <see cref="RebaseCommand.Arguments"/>).
/// </summary>
public sealed record RebasePreview(
    RebasePreviewKind Kind,
    IReadOnlyList<RebaseCommit> Commits,
    RebaseCommits Heads,
    string OntoArgument)
{
    public int Dropped { get; init; }

    public int Flattened { get; init; }

    public RebaseStop? StopsAt { get; init; }

    /// <summary>Why there is no conflict preview ("No conflict preview for more than 100 commits"); null otherwise.</summary>
    public string? UnknownReason { get; init; }

    /// <summary>The branch's upstream ("origin/feature"), or null when it has none.</summary>
    public string? Upstream { get; init; }

    public int Pushed { get; init; }

    /// <summary>How many commits a fast-forward moves the branch by; 0 for the other kinds.</summary>
    public int FastForwardCount { get; init; }
}

public enum RebaseOutcome
{
    /// <summary>Nothing moved.</summary>
    UpToDate,
    FastForwarded,

    /// <summary>Every commit was replayed (for cherry-pick and revert: the sequence finished).</summary>
    Replayed,

    /// <summary>The operation stopped at <see cref="RebaseResult.Step"/> of <see cref="RebaseResult.Total"/>, with <see cref="RebaseResult.ConflictPaths"/>.</summary>
    Stopped,

    /// <summary>An interactive rebase paused after an <c>edit</c> step, without conflicts, so the commit's files can be changed.</summary>
    EditStopped,

    /// <summary>
    /// A cherry-pick or revert is paused at a commit that has nothing left to commit (a resolution that kept HEAD's
    /// version, or an already-applied commit on Git without <c>--empty=drop</c>): Continue cannot commit it, Skip goes on.
    /// </summary>
    Empty
}

/// <summary>
/// The result of a rebase, Continue or Skip, read from the repository's state rather than Git's text.
/// <see cref="RewroteUpstreamCommits"/>: the replayed commits included some already on the branch's upstream, so the
/// branch now needs a force push. <see cref="AutostashConflicted"/>: as for merge, the stash is kept.
/// </summary>
public sealed record RebaseResult(RebaseOutcome Outcome, int Step, int Total, IReadOnlyList<string> ConflictPaths)
{
    public bool AutostashConflicted { get; init; }

    public bool RewroteUpstreamCommits { get; init; }

    /// <summary>Cherry-pick, revert: how many commits the run added to HEAD (lower than the picked count when some were dropped as empty).</summary>
    public int Added { get; init; }
}

/// <summary>The <c>git rebase</c> command for a request: what the service runs and what the dialog shows.</summary>
public static class RebaseCommand
{
    /// <summary>
    /// <c>rebase --merge --no-rebase-merges [--no-update-refs] --no-autosquash --autostash|--no-autostash &lt;onto&gt;</c>.
    /// Every flag config could change is explicit (<c>rebase.backend</c>, <c>rebase.rebaseMerges</c>,
    /// <c>rebase.updateRefs</c>, <c>rebase.autoSquash</c>, <c>rebase.autoStash</c>). <c>--no-update-refs</c> needs Git 2.38;
    /// older Git has no update-refs to turn off.
    /// </summary>
    public static IReadOnlyList<string> Arguments(RebaseRequest request, string? ontoArgument = null, bool canUpdateRefs = true)
    {
        List<string> arguments = ["rebase", "--merge", "--no-rebase-merges"];
        if (canUpdateRefs)
        {
            arguments.Add("--no-update-refs");
        }

        arguments.AddRange(["--no-autosquash", request.AutoStash ? "--autostash" : "--no-autostash", ontoArgument ?? request.OntoRef]);
        return arguments;
    }
}

/// <summary>Rebase features that depend on the Git version. A version that cannot be read is assumed new enough.</summary>
public static class GitRebaseSupport
{
    /// <summary><c>git merge-tree --merge-base</c> (the replay simulation) arrived in Git 2.40.</summary>
    public static GitVersion ConflictPreviewMinimum { get; } = new(2, 40, 0);

    /// <summary><c>git rebase --[no-]update-refs</c> arrived in Git 2.38.</summary>
    public static GitVersion UpdateRefsMinimum { get; } = new(2, 38, 0);

    /// <summary>The simulation stops being worth its cost past this many commits.</summary>
    public const int ConflictPreviewLimit = 100;

    public static bool CanPreviewConflicts(string? versionText) => AtLeast(versionText, ConflictPreviewMinimum);

    public static bool CanUpdateRefs(string? versionText) => AtLeast(versionText, UpdateRefsMinimum);

    private static bool AtLeast(string? versionText, GitVersion minimum) =>
        GitVersion.TryParse(versionText) is not { } found || found.CompareTo(minimum) >= 0;
}
