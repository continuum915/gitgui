using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// The folders (<c>gitgui-rebase-&lt;guid&gt;</c> in the worktree's Git directory) that hold an interactive rebase's todo
/// and message files. They must outlive edit stops and conflicts, so they are removed once no rebase is in progress.
/// </summary>
internal static class RebaseMessageFolders
{
    /// <summary>A new, empty folder for one run.</summary>
    public static async Task<string> CreateAsync(RebaseGit git)
    {
        var path = await git.GitPathAsync(RebaseTodo.FolderPrefix + Guid.NewGuid().ToString("N"))
            ?? throw new GitCommandException("Git could not say where its folder is.", new GitCommandResult(1, string.Empty, string.Empty));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Removes every message folder, unless a rebase is still in progress (it may still need them).</summary>
    public static async Task RemoveAsync(RebaseGit git)
    {
        if (await git.RebaseFolderAsync() is not null || await git.GitPathAsync(RebaseTodo.FolderPrefix) is not { } probe)
        {
            return;
        }

        var gitDirectory = Path.GetDirectoryName(probe);
        if (gitDirectory is null || !Directory.Exists(gitDirectory))
        {
            return;
        }

        foreach (var folder in Directory.EnumerateDirectories(gitDirectory, RebaseTodo.FolderPrefix + "*"))
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Left for the next read; the folder only holds the app's own small files.
            }
        }
    }
}
