using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>Scripted file histories, uncommitted changes, tracked files and blames. Its own class, like <see cref="FakeCompare"/>.</summary>
internal sealed class FakeFileHistory : IGitFileHistoryService, IGitBlameService
{
    /// <summary>Each file's history from HEAD by path, newest first. A path not listed has none.</summary>
    public Dictionary<string, List<FileRevision>> Histories { get; } = new(StringComparer.Ordinal);

    /// <summary>Uncommitted changes against HEAD by path.</summary>
    public Dictionary<string, GitCommitFile> Uncommitted { get; } = new(StringComparer.Ordinal);

    public List<string> Tracked { get; } = new();

    public List<(FileHistoryStart Start, string Path, int Take)> LogCalls { get; } = new();

    public int TrackedCalls { get; private set; }

    /// <summary>Awaited at the start of each log read, to hold it open.</summary>
    public Func<CancellationToken, Task>? LogHook { get; set; }

    public Exception? Failure { get; set; }

    public async Task<FileHistoryPage> LogAsync(string repositoryPath, FileHistoryStart start, string path, int take, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        LogCalls.Add((start, path, take));
        if (LogHook is { } hook)
        {
            await hook(cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfFailing();
        var all = Histories.GetValueOrDefault(path) ?? [];
        var from = start.IsHead ? all : all.SkipWhile(r => r.Commit.Id != start.CommitId).ToList();
        return new FileHistoryPage(from.Take(take).ToArray(), from.Count > take);
    }

    public Task<GitCommitFile?> UncommittedAsync(string repositoryPath, string path, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        return Task.FromResult(Uncommitted.GetValueOrDefault(path));
    }

    public Task<IReadOnlyList<string>> TrackedFilesAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        TrackedCalls++;
        return Task.FromResult<IReadOnlyList<string>>(Tracked.ToArray());
    }

    /// <summary>Blames by (revision, path); the working file's revision is null. A pair not listed is <see cref="BlameFile.Missing"/>.</summary>
    public Dictionary<(string? Revision, string Path), BlameFile> Blames { get; } = new();

    public List<(string? Revision, string Path, bool IgnoreWhitespace)> BlameCalls { get; } = new();

    /// <summary>Awaited at the start of each blame, to hold it open.</summary>
    public Func<CancellationToken, Task>? BlameHook { get; set; }

    public Exception? BlameFailure { get; set; }

    public async Task<BlameFile> BlameAsync(string repositoryPath, string? revision, string path, bool ignoreWhitespace, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        BlameCalls.Add((revision, path, ignoreWhitespace));
        if (BlameHook is { } hook)
        {
            await hook(cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return BlameFailure is { } failure ? throw failure : Blames.GetValueOrDefault((revision, path), BlameFile.Missing);
    }

    /// <summary>
    /// A text blame from (commit, line text) pairs, one per line; each commit's details come from <paramref name="commits"/>.
    /// </summary>
    public static BlameFile Blame(IReadOnlyList<BlameCommit> commits, params (string CommitId, string Text)[] lines) =>
        new(
            BlameFileKind.Text,
            lines.Select((line, index) => new BlameLine(index + 1, line.CommitId, index + 1)).ToArray(),
            commits.ToDictionary(c => c.Id, StringComparer.Ordinal),
            string.Join('\n', lines.Select(line => line.Text)))
        { LineCount = lines.Length };

    /// <summary>A revision of <paramref name="path"/> in a commit with the given subject; its id is derived from <paramref name="number"/>.</summary>
    public static FileRevision Revision(int number, string subject, string path, GitFileState state = GitFileState.Modified, string? from = null, int parents = 1) =>
        new(
            new GitCommitSummary(Id(number), subject, "Mara Okafor", DateTimeOffset.Now.AddDays(-number), Enumerable.Range(1, parents).Select(p => Id(number * 10 + p)).ToArray()),
            new GitCommitFile(path, from, state));

    public static string Id(int number) => $"{unchecked((uint)number * 2654435761u):x8}".PadRight(40, 'a');

    private void ThrowIfFailing()
    {
        if (Failure is { } failure)
        {
            throw failure;
        }
    }
}
