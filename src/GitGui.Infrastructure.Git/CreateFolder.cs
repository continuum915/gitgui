using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// The folder a clone or init goes into: checks it before the run, and after a failure or Cancel removes what the run
/// created. A folder that existed before (empty) is kept and only emptied again; it is never deleted.
/// </summary>
internal sealed class CreateFolder
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(100);
    private const int Attempts = 30;

    private CreateFolder(string path, string? createdRoot, string workingDirectory)
    {
        Path = path;
        CreatedRoot = createdRoot;
        WorkingDirectory = workingDirectory;
    }

    public string Path { get; }

    /// <summary>The topmost folder that did not exist before the run (the target or a missing parent), or null when the target existed.</summary>
    public string? CreatedRoot { get; }

    /// <summary>The nearest folder that exists, to run Git in.</summary>
    public string WorkingDirectory { get; }

    public static CreateTarget Inspect(string location, string folderName)
    {
        var parent = DriveRoot(location.Trim());
        var name = folderName.Trim();
        var raw = parent.Length == 0 ? name : $"{parent.TrimEnd('\\', '/')}{System.IO.Path.DirectorySeparatorChar}{name}";
        if (parent.Length == 0 || name.Length == 0 || name is "." or ".." || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
        {
            return new CreateTarget(raw, CreateTargetState.Invalid);
        }

        try
        {
            return System.IO.Path.IsPathFullyQualified(parent) ? Inspect(System.IO.Path.GetFullPath(System.IO.Path.Combine(parent, name))) : new CreateTarget(raw, CreateTargetState.Invalid);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new CreateTarget(raw, CreateTargetState.Invalid);
        }
    }

    // A Location of just "J:" means the drive's root. Windows reads "J:" as the current folder on J, which is not a full
    // path, so the target would be refused until a backslash was typed.
    private static string DriveRoot(string location) =>
        OperatingSystem.IsWindows() && location.Length == 2 && char.IsAsciiLetter(location[0]) && location[1] == ':'
            ? location + System.IO.Path.DirectorySeparatorChar
            : location;

    public static CreateTarget Inspect(string path)
    {
        if (File.Exists(path))
        {
            return new CreateTarget(path, CreateTargetState.NotAFolder);
        }

        if (!Directory.Exists(path))
        {
            return new CreateTarget(path, CreateTargetState.Missing);
        }

        return new CreateTarget(path, Directory.EnumerateFileSystemEntries(path).Any() ? CreateTargetState.NotEmpty : CreateTargetState.Empty);
    }

    /// <summary>Checks <paramref name="path"/> and records what exists, before Git runs. Refuses a target that is not usable.</summary>
    public static CreateFolder Prepare(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !System.IO.Path.IsPathFullyQualified(path))
        {
            throw Refusal("Choose a location (a full folder path) and a folder name.");
        }

        var full = System.IO.Path.GetFullPath(path);
        var target = Inspect(full);
        if (!target.IsUsable)
        {
            throw Refusal(target.Problem!);
        }

        var existing = full;
        string? created = null;
        while (!Directory.Exists(existing))
        {
            created = existing;
            existing = System.IO.Path.GetDirectoryName(existing) ?? throw Refusal($"{full} is not on a drive that exists.");
        }

        return new CreateFolder(full, created, existing);
    }

    /// <summary>Undoes the run: deletes what it created, or empties the folder that was empty before. Retries while Windows holds files open.</summary>
    public async Task CleanUpAsync(string? reason)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (CreatedRoot is { } root)
                {
                    Delete(root);
                }
                else
                {
                    Empty(Path);
                }

                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && attempt < Attempts)
            {
                await Task.Delay(RetryDelay, CancellationToken.None);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                var removed = CreatedRoot ?? Path;
                throw Refusal($"{reason} Could not remove {removed}; delete it yourself.".Trim());
            }
        }
    }

    private static void Delete(string folder)
    {
        if (Directory.Exists(folder))
        {
            Empty(folder);
            Directory.Delete(folder);
        }
    }

    // Git marks object files read-only, which Directory.Delete refuses on Windows.
    private static void Empty(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            if (entry is DirectoryInfo directory)
            {
                directory.Delete(recursive: true);
            }
            else
            {
                entry.Delete();
            }
        }
    }

    private static GitCommandException Refusal(string message) => new(message, new GitCommandResult(1, string.Empty, string.Empty), isRefusal: true);
}
