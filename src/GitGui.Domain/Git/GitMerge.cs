namespace GitGui.Domain.Git;

/// <summary>How a merge combines the source with the current branch.</summary>
public enum MergeMode
{
    /// <summary>Fast-forward when possible, otherwise a merge commit (<c>--ff</c>, explicit so <c>merge.ff</c> cannot change it).</summary>
    Default,

    /// <summary>Always a merge commit (<c>--no-ff</c>).</summary>
    NoFastForward,

    /// <summary>Stage the combined changes without committing or recording a merge (<c>--squash</c>).</summary>
    Squash,

    /// <summary>Only move the branch forward; Git refuses otherwise (<c>--ff-only</c>).</summary>
    FastForwardOnly
}

/// <summary>Merge <paramref name="SourceRef"/> (a full ref such as <c>refs/heads/x</c>) into HEAD.</summary>
public sealed record MergeRequest(string SourceRef, MergeMode Mode, bool AutoStash);

public enum MergePreviewKind
{
    /// <summary>The source is already in HEAD; there is nothing to merge.</summary>
    UpToDate,

    /// <summary>HEAD is an ancestor of the source, so the branch can just move forward.</summary>
    FastForward,

    /// <summary>A real merge with no conflicts.</summary>
    Clean,

    /// <summary>A real merge that will stop with conflicts in <see cref="MergePreview.ConflictPaths"/>.</summary>
    Conflicts,

    /// <summary>A real merge whose conflicts could not be predicted (Git older than 2.38).</summary>
    Unknown,

    /// <summary>The two have no common history; Git refuses to merge them.</summary>
    Unrelated
}

/// <summary>The commits HEAD and the merge source pointed at, so a later merge can tell whether either moved.</summary>
public sealed record MergeCommits(string HeadId, string SourceId);

/// <summary>
/// What a merge would do, read without changing anything. <see cref="Commits"/> are the commits the preview saw.
/// <see cref="SourceArgument"/> is how the merge names the source (see <see cref="MergeCommand.ShortName"/>), for
/// showing the exact command.
/// </summary>
public sealed record MergePreview(
    MergePreviewKind Kind,
    int CommitCount,
    IReadOnlyList<string> ConflictPaths,
    MergeCommits Commits,
    string SourceArgument);

public enum MergeOutcome
{
    /// <summary>Git found nothing to merge.</summary>
    UpToDate,
    FastForwarded,

    /// <summary>A merge commit was created.</summary>
    Committed,

    /// <summary>The combined changes are staged; committing them finishes the squash.</summary>
    Squashed,

    /// <summary>The merge stopped with conflicts in <see cref="MergeResult.ConflictPaths"/>.</summary>
    Conflicted,

    /// <summary>The merge is in progress without conflicts (for example a hook stopped the commit); committing finishes it.</summary>
    Stopped
}

/// <summary>
/// The result of a merge, read from the repository's state rather than Git's text. <see cref="AutostashConflicted"/>:
/// the merge finished, but restoring the stashed changes conflicted: they are kept in the stash list and
/// <see cref="ConflictPaths"/> are the paths left with conflict markers.
/// </summary>
public sealed record MergeResult(MergeOutcome Outcome, IReadOnlyList<string> ConflictPaths, bool AutostashConflicted = false);

/// <summary>The <c>git merge</c> command for a request: what the service runs and what the dialog shows.</summary>
public static class MergeCommand
{
    /// <summary>
    /// <c>merge &lt;mode&gt; [--autostash|--no-autostash] --no-edit -- &lt;source&gt;</c>. The mode flag is always explicit and
    /// so is the autostash choice (when Git supports it), so <c>merge.ff</c> and <c>merge.autoStash</c> config cannot change
    /// what the dialog showed. <c>--no-edit</c> takes Git's message without opening an editor.
    /// </summary>
    public static IReadOnlyList<string> Arguments(MergeRequest request, bool canAutostash, string? sourceArgument = null)
    {
        List<string> arguments = ["merge", ModeFlag(request.Mode)];
        if (canAutostash)
        {
            arguments.Add(request.AutoStash ? "--autostash" : "--no-autostash");
        }

        arguments.AddRange(["--no-edit", "--", sourceArgument ?? request.SourceRef]);
        return arguments;
    }

    /// <summary>
    /// The name Git's merge message should show: <c>refs/heads/x</c> → <c>x</c>, <c>refs/remotes/o/x</c> → <c>o/x</c>
    /// ("Merge branch 'x'" rather than "Merge branch 'refs/heads/x'"). Null for any other ref, or one that would start
    /// with '-'. The caller still checks that the short name resolves to the same ref (a tag can shadow it).
    /// </summary>
    public static string? ShortName(string fullRef)
    {
        string[] prefixes = ["refs/heads/", "refs/remotes/"];
        var prefix = prefixes.FirstOrDefault(candidate => fullRef.StartsWith(candidate, StringComparison.Ordinal));
        var name = prefix is null ? null : fullRef[prefix.Length..];
        return string.IsNullOrEmpty(name) || name.StartsWith('-') ? null : name;
    }

    private static string ModeFlag(MergeMode mode) => mode switch
    {
        MergeMode.NoFastForward => "--no-ff",
        MergeMode.Squash => "--squash",
        MergeMode.FastForwardOnly => "--ff-only",
        _ => "--ff"
    };
}

/// <summary>Merge features that depend on the Git version. A version that cannot be read is assumed new enough.</summary>
public static class GitMergeSupport
{
    /// <summary><c>git merge-tree --write-tree</c> (conflict preview) arrived in Git 2.38.</summary>
    public static GitVersion ConflictPreviewMinimum { get; } = new(2, 38, 0);

    /// <summary><c>git merge --autostash</c> arrived in Git 2.27.</summary>
    public static GitVersion AutostashMinimum { get; } = new(2, 27, 0);

    public static bool CanPreviewConflicts(string? versionText) => AtLeast(versionText, ConflictPreviewMinimum);

    public static bool CanAutostash(string? versionText) => AtLeast(versionText, AutostashMinimum);

    private static bool AtLeast(string? versionText, GitVersion minimum) =>
        GitVersion.TryParse(versionText) is not { } found || found.CompareTo(minimum) >= 0;
}
