namespace GitGui.Domain.Git;

/// <summary>
/// Cherry-pick <paramref name="CommitIds"/> (full ids, in any order: they are applied oldest first) onto HEAD.
/// <paramref name="AddSourceLine"/> adds Git's "(cherry picked from commit …)" line (<c>-x</c>). <paramref name="ClearLeftover"/>:
/// the dialog showed the leftover-list callout, so the run first clears it with <c>git cherry-pick --quit</c>.
/// </summary>
public sealed record CherryPickRequest(IReadOnlyList<string> CommitIds, bool AddSourceLine, bool ClearLeftover);

/// <summary>
/// Revert <paramref name="CommitId"/> with a new commit. <paramref name="Mainline"/> is the parent a merge is reverted
/// against (1: undo the merge of the second parent); null for an ordinary commit.
/// </summary>
public sealed record RevertRequest(string CommitId, int? Mainline)
{
    /// <summary>The dialog knew about a leftover list (<see cref="RevertPreview.HasLeftover"/>), so the run clears it first.</summary>
    public bool ClearLeftover { get; init; }
}

public enum ResetMode
{
    /// <summary><c>--soft</c>: the leaving commits' changes and staged work stay staged.</summary>
    Soft,

    /// <summary><c>--mixed</c>: everything stays in the files, nothing staged.</summary>
    Mixed,

    /// <summary><c>--hard</c>: the files match the target; uncommitted changes to tracked files are lost.</summary>
    Hard
}

/// <summary>Reset the current branch (or detached HEAD) to <paramref name="TargetId"/>. <paramref name="BackUp"/>: store uncommitted work as a stash first.</summary>
public sealed record ResetRequest(string TargetId, ResetMode Mode, bool BackUp);

/// <summary>One commit of the branch being cherry-picked from that HEAD does not contain.</summary>
/// <param name="AlreadyApplied">A patch-equivalent commit is already in HEAD (<c>--cherry-mark</c> '=').</param>
/// <param name="IsMerge">A merge commit, which the app does not cherry-pick.</param>
public sealed record CherryPickCandidate(GitCommitSummary Commit, bool AlreadyApplied, bool IsMerge)
{
    /// <summary>Whether the row can be ticked.</summary>
    public bool CanPick => !AlreadyApplied && !IsMerge;
}

/// <summary>
/// The branch's commits not in HEAD, newest first (capped; <see cref="More"/> were left out), read without changing anything.
/// <see cref="HasLeftover"/>: an earlier cherry-pick or revert left <c>.git/sequencer/</c> behind. <see cref="StopsAt"/> and
/// <see cref="UnknownReason"/> describe the simulated pick of the ticked commits (null until one was simulated).
/// </summary>
public sealed record CherryPickPreview(
    IReadOnlyList<CherryPickCandidate> Candidates,
    string HeadId,
    bool HasLeftover,
    RebaseStop? StopsAt,
    string? UnknownReason)
{
    /// <summary>How many commits beyond the listed ones the branch has that HEAD does not.</summary>
    public int More { get; init; }
}

/// <summary>
/// What reverting <see cref="Commit"/> on HEAD would do. <see cref="MergedName"/> names a merge's second parent ("feature",
/// else its short id); null for an ordinary commit. <see cref="StopsAt"/> holds the conflicted paths of the simulated revert.
/// </summary>
public sealed record RevertPreview(RebaseCommit Commit, string HeadId, bool IsMerge, bool HasLeftover)
{
    public string? MergedName { get; init; }

    public RebaseStop? StopsAt { get; init; }

    public string? UnknownReason { get; init; }
}

/// <summary>
/// What resetting HEAD to <paramref name="TargetId"/> would do. <paramref name="Leaving"/> are the commits in
/// <c>target..HEAD</c> (capped).
/// </summary>
public sealed record ResetPreview(string HeadId, string TargetId, IReadOnlyList<RebaseCommit> Leaving)
{
    /// <summary>How many leaving commits are reachable from no other branch or remote-tracking ref (only the reflog keeps them).</summary>
    public int Unique { get; init; }

    /// <summary>How many leaving commits are on <see cref="Upstream"/>.</summary>
    public int Pushed { get; init; }

    /// <summary>The branch's upstream ("origin/main"), or null when it has none.</summary>
    public string? Upstream { get; init; }

    /// <summary>Paths with uncommitted changes to tracked files, which a hard reset drops.</summary>
    public IReadOnlyList<string> LostPaths { get; init; } = [];

    /// <summary>Paths untracked now that the target tracks: a hard reset replaces them with the target's version.</summary>
    public IReadOnlyList<string> OverwrittenUntracked { get; init; } = [];

    /// <summary>All commits leaving the branch, including those past the cap.</summary>
    public int LeavingCount { get; init; }

    /// <summary>How many commits the target has that HEAD lacks (<c>HEAD..target</c>): the branch moves forward by these. 0 when the target is in HEAD's history.</summary>
    public int Forward { get; init; }
}

/// <summary>A finished reset: where HEAD was (for Undo) and the backup stash ("stash@{0}"), if one was made.</summary>
public sealed record ResetResult(string OldHeadId, string? Backup)
{
    /// <summary>The branch that was reset (<c>refs/heads/main</c>), or null for a detached HEAD: Undo refuses on another one.</summary>
    public string? Branch { get; init; }
}

/// <summary>The commands of the commit actions: what the service runs and what the dialogs show.</summary>
public static class CommitActionCommand
{
    /// <summary>
    /// <c>cherry-pick [--empty=drop] [-x] &lt;oldest&gt; … &lt;newest&gt;</c>. Git applies commits in argument order, so the
    /// ids are sorted by <paramref name="newestFirst"/> (the commits as History lists them), whatever the request's order.
    /// <c>--empty=drop</c> needs Git 2.45 (<see cref="CommitActionSupport.CanDropEmpty"/>); without it an already-applied
    /// commit pauses as an empty pick.
    /// </summary>
    public static IReadOnlyList<string> CherryPick(CherryPickRequest request, IReadOnlyList<string> newestFirst, bool canDropEmpty = true)
    {
        if (request.CommitIds.Count == 0)
        {
            throw new ArgumentException("Choose at least one commit to cherry-pick.", nameof(request));
        }

        var position = newestFirst.Select((id, index) => (id, index)).ToDictionary(pair => pair.id, pair => pair.index, StringComparer.Ordinal);
        foreach (var id in request.CommitIds)
        {
            CheckId(id, nameof(request));
            if (!position.ContainsKey(id))
            {
                throw new ArgumentException($"{id} is not among the commits that can be cherry-picked.", nameof(request));
            }
        }

        List<string> arguments = ["cherry-pick"];
        if (canDropEmpty)
        {
            arguments.Add("--empty=drop");
        }

        if (request.AddSourceLine)
        {
            arguments.Add("-x");
        }

        arguments.AddRange(request.CommitIds.Distinct(StringComparer.Ordinal).OrderByDescending(id => position[id]));
        return arguments;
    }

    /// <summary><c>revert --no-edit [-m &lt;mainline&gt;] &lt;id&gt;</c>: Git's default message, no editor.</summary>
    public static IReadOnlyList<string> Revert(RevertRequest request)
    {
        CheckId(request.CommitId, nameof(request));
        List<string> arguments = ["revert", "--no-edit"];
        if (request.Mainline is { } mainline)
        {
            if (mainline < 1)
            {
                throw new ArgumentException("A merge is reverted against parent 1 or later.", nameof(request));
            }

            arguments.AddRange(["-m", mainline.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        }

        arguments.Add(request.CommitId);
        return arguments;
    }

    /// <summary><c>reset --soft|--mixed|--hard &lt;id&gt;</c>.</summary>
    public static IReadOnlyList<string> Reset(ResetRequest request)
    {
        CheckId(request.TargetId, nameof(request));
        var mode = request.Mode switch
        {
            ResetMode.Soft => "--soft",
            ResetMode.Hard => "--hard",
            _ => "--mixed"
        };
        return ["reset", mode, request.TargetId];
    }

    /// <summary>
    /// <c>reset --soft|--mixed &lt;old head&gt;</c>: puts the branch back where <paramref name="result"/> found it. Hard is not
    /// undone this way (its uncommitted changes are in the backup stash), so it is an argument error.
    /// </summary>
    public static IReadOnlyList<string> UndoReset(ResetRequest request, ResetResult result) =>
        request.Mode == ResetMode.Hard
            ? throw new ArgumentException("A hard reset is undone from its backup stash and the reflog, not by Undo.", nameof(request))
            : Reset(new ResetRequest(result.OldHeadId, request.Mode, false));

    /// <summary>The backup stash's message before a hard reset: "GitGui backup before reset to a1b2c3d".</summary>
    public static string ResetBackupMessage(string targetId) => $"{GitStash.BackupPrefix}reset to {targetId[..Math.Min(7, targetId.Length)]}";

    /// <summary>Whether <paramref name="id"/> is a (possibly abbreviated) hexadecimal object id: never an option or a revision expression.</summary>
    public static bool IsCommitId(string id) => id.Length is >= 4 and <= 64 && id.All(char.IsAsciiHexDigit);

    private static void CheckId(string id, string parameter)
    {
        if (!IsCommitId(id))
        {
            throw new ArgumentException($"'{id}' is not a commit id.", parameter);
        }
    }
}

/// <summary>Commit-action features that depend on the Git version. A version that cannot be read is assumed new enough.</summary>
public static class CommitActionSupport
{
    /// <summary><c>git cherry-pick --empty=drop</c> arrived in Git 2.45.</summary>
    public static GitVersion DropEmptyMinimum { get; } = new(2, 45, 0);

    /// <summary>The candidate list stops here ("and N more").</summary>
    public const int CandidateLimit = 200;

    /// <summary>The reset preview lists this many leaving commits ("and N more").</summary>
    public const int LeavingLimit = 50;

    public static bool CanDropEmpty(string? versionText) =>
        GitVersion.TryParse(versionText) is not { } found || found.CompareTo(DropEmptyMinimum) >= 0;
}
