using System.Globalization;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The words for a worktree branch's distance from the base: "3 not in main" on its row, a merged pill, a tooltip, and a
/// line in the Remove confirmation. Never "unmerged": the app uses that word for conflicted files.
/// </summary>
public sealed record WorktreeBaseText(GitBase Base, string Branch, GitBaseDistance Distance)
{
    /// <summary>The text for <paramref name="worktree"/>, or null when it has none to show (see <see cref="GitBaseDistances.For"/>).</summary>
    public static WorktreeBaseText? For(GitBaseDistances? distances, GitWorktree worktree) =>
        distances?.For(worktree) is { } distance ? new WorktreeBaseText(distances.Base, worktree.Branch!, distance) : null;

    public bool IsMerged => Distance.IsMerged;

    /// <summary>"3 not in main", for the row's branch line.</summary>
    public string Short => $"{Count(Distance.NotInBase)} not in {Base.LocalName}";

    /// <summary>The tooltip: both directions, and the fetch caveat for a remote base.</summary>
    public string Explanation => string.Join(" ", new[]
    {
        IsMerged ? $"Everything on {Branch} is in {Base.Name}." : NotIn,
        Distance.BaseOnly > 0 ? $"{Base.Name} has {Commits(Distance.BaseOnly)} {Branch} does not." : null,
        Base.IsRemote ? "As of the last fetch." : null
    }.OfType<string>());

    /// <summary>The Remove confirmation's line. Remove keeps the branch, so nothing here is lost.</summary>
    public string RemoveLine => IsMerged
        ? $"Everything on {Branch} is in {Base.Name}."
        : $"{NotIn} The branch is kept, so they are not lost.";

    private string NotIn => $"{Commits(Distance.NotInBase)} on {Branch} {(Distance.NotInBase == 1 ? "is" : "are")} not in {Base.Name}.";

    private static string Commits(int count) => count == 1 ? "1 commit" : $"{Count(count)} commits";

    private static string Count(int count) => count.ToString(CultureInfo.InvariantCulture);
}
