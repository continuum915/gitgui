using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// The temporary pack files (<c>objects/pack/tmp_pack_*</c>) that existed before a fetch, so that after a cancelled fetch
/// only the ones it created are removed. One that cannot be deleted (another Git is writing it) is left.
/// </summary>
internal sealed class TempPacks
{
    private const string Pattern = "tmp_pack_*";

    // The Job Object has ended Git, but Windows can release a killed process's file a moment later.
    private const int DeleteAttempts = 5;
    private static readonly TimeSpan DeleteRetryDelay = TimeSpan.FromMilliseconds(100);

    private readonly string _folder;
    private readonly HashSet<string> _before;

    private TempPacks(string folder, HashSet<string> before)
    {
        _folder = folder;
        _before = before;
    }

    public static async Task<TempPacks> ListAsync(
        IGitProcessRunner runner,
        string repositoryPath,
        GitExecutableInfo executable,
        CancellationToken cancellationToken)
    {
        // --git-path follows worktrees (the shared object folder) and GIT_OBJECT_DIRECTORY; it may print a relative path.
        var result = await runner.RunAsync(executable.ExecutablePath, repositoryPath, ["rev-parse", "--git-path", "objects/pack"], cancellationToken);
        result.EnsureSuccess("Unable to find the repository's pack folder.");
        var folder = Path.GetFullPath(Path.Combine(repositoryPath, result.StandardOutput.Trim()));
        return new TempPacks(folder, Files(folder));
    }

    /// <summary>Deletes the temporary packs that appeared since <see cref="ListAsync"/>; never throws.</summary>
    public async Task RemoveNewAsync()
    {
        foreach (var file in Files(_folder).Where(file => !_before.Contains(file)))
        {
            await TryDeleteAsync(file);
        }
    }

    private static HashSet<string> Files(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, Pattern).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static async Task TryDeleteAsync(string file)
    {
        for (var attempt = 1; attempt <= DeleteAttempts; attempt++)
        {
            try
            {
                // Git creates pack files read-only, which on Windows refuses a delete.
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
                return;
            }
            catch (FileNotFoundException)
            {
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt < DeleteAttempts)
                {
                    await Task.Delay(DeleteRetryDelay);
                }
            }
        }
    }
}
