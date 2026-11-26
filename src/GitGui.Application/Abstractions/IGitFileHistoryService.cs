using GitGui.Domain.Git;

namespace GitGui.Application.Abstractions;

/// <summary>Read-only history of one file. Nothing here changes the repository.</summary>
public interface IGitFileHistoryService
{
    /// <summary>
    /// The newest <paramref name="take"/> commits that changed <paramref name="path"/> from <paramref name="start"/>,
    /// following renames and copies, each merge once against its first parent. <see cref="FileHistoryPage.HasMore"/> says
    /// Git had more; a longer list is read again with a larger <paramref name="take"/> (Git's --skip is wrong with --follow).
    /// Empty on an unborn branch.
    /// </summary>
    Task<FileHistoryPage> LogAsync(
        string repositoryPath,
        FileHistoryStart start,
        string path,
        int take,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>The file's uncommitted change against HEAD (staged and unstaged together) with its line counts, or null when it has none.</summary>
    Task<GitCommitFile?> UncommittedAsync(
        string repositoryPath,
        string path,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);

    /// <summary>Every file tracked in the index (<c>git ls-files</c>), as repository-relative paths with forward slashes.</summary>
    Task<IReadOnlyList<string>> TrackedFilesAsync(
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default);
}
