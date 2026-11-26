using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>Scripted conflicted files for the built-in merge tool. Its own class, like <see cref="FakeMerge"/>.</summary>
internal sealed class FakeConflicts : IGitConflictService
{
    /// <summary>What a read returns, by path; a path without one reads as not editable.</summary>
    public Dictionary<string, ConflictFile> Files { get; } = new(StringComparer.Ordinal);

    public List<string> Reads { get; } = new();

    public List<(string Path, string Text, string ExpectedHash, bool Overwrite)> Writes { get; } = new();

    public List<(string Path, ConflictSide Side)> Sides { get; } = new();

    /// <summary>Paths whose next write finds the file changed on disk (cleared by an overwrite).</summary>
    public HashSet<string> ChangedOnDisk { get; } = new(StringComparer.Ordinal);

    /// <summary>Runs after a write or a side was taken, e.g. to change the fake status the refresh will read.</summary>
    public Action<string>? Written { get; set; }

    /// <summary>A text conflict made from <paramref name="mergeFileOutput"/> (the app's 32-marker form).</summary>
    public static ConflictFile Text(string path, string mergeFileOutput, string hash = "h1", IReadOnlyList<string?>? saved = null, bool edited = false) =>
        new(path, ConflictFileKind.Text, ConflictText.Parse(mergeFileOutput), new ConflictWorkingFile(hash, ConflictEncoding.Utf8, "\n", edited, saved));

    /// <summary>"a", two regions (B-main | B-feat, E-main | E-feat) around "c", "d".</summary>
    public static string TwoRegions()
    {
        string Open = new string('<', 32) + " CURRENT", Base = new string('|', 32) + " BASE", Sep = new('=', 32), Close = new string('>', 32) + " INCOMING";
        return string.Join('\n', "a", Open, "B-main", Base, "b", Sep, "B-feat", Close, "c", "d", Open, "E-main", Base, "e", Sep, "E-feat", Close) + "\n";
    }

    public Task<ConflictFile> ReadAsync(string repositoryPath, string relativePath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        Reads.Add(relativePath);
        return Task.FromResult(Files.TryGetValue(relativePath, out var file)
            ? file
            : new ConflictFile(relativePath, ConflictFileKind.NotEditable, null, new ConflictWorkingFile("", ConflictEncoding.Utf8, "\n", false)));
    }

    public Task<ConflictWriteResult> WriteAsync(
        string repositoryPath, string relativePath, string text, ConflictEncoding encoding, string expectedHash, bool overwrite, CancellationToken cancellationToken = default)
    {
        if (!overwrite && ChangedOnDisk.Contains(relativePath))
        {
            return Task.FromResult(ConflictWriteResult.ChangedOnDisk);
        }

        ChangedOnDisk.Remove(relativePath);
        Writes.Add((relativePath, text, expectedHash, overwrite));
        Written?.Invoke(relativePath);
        return Task.FromResult(ConflictWriteResult.Written);
    }

    public Task TakeSideAsync(string repositoryPath, string relativePath, ConflictSide side, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        Sides.Add((relativePath, side));
        Written?.Invoke(relativePath);
        return Task.CompletedTask;
    }
}
