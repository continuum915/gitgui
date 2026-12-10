using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>The three ignore files Git reads (see <see cref="IgnoreDestination"/>), found the way Git finds them.</summary>
public interface IGitIgnoreService
{
    /// <summary>
    /// The full path of the destination's file for the worktree at <paramref name="repositoryPath"/>, whether or not it
    /// exists yet. A linked worktree shares the main repository's <c>info/exclude</c>.
    /// </summary>
    Task<string> LocateAsync(
        string repositoryPath,
        IgnoreDestination destination,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Appends the lines the file does not already hold (see <see cref="IgnoreFileText.Append"/>), creating the file and
    /// its folder when missing. Returns how many lines were added.
    /// </summary>
    Task<int> AppendAsync(
        string repositoryPath,
        IgnoreDestination destination,
        IReadOnlyList<string> lines,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
