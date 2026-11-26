using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// <c>git blame --porcelain</c> of a commit's file or the working file. The file is read first (the blob, or the file on
/// disk): a missing path, a NUL in the first 8,000 bytes (Git's own binary test; Git blames binary files without
/// complaint) or the size and line caps answer without running blame. Only hexadecimal ids reach Git as the revision.
/// </summary>
public sealed class GitBlameService : IGitBlameService
{
    /// <summary>Porcelain is about 140 bytes per line, so 20,000 lines fit with room to spare.</summary>
    private const int MaxOutputChars = 8_000_000;

    private const int BinaryProbe = 8_000;

    private readonly IGitProcessRunner _processRunner;

    public GitBlameService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<BlameFile> BlameAsync(
        string repositoryPath,
        string? revision,
        string path,
        bool ignoreWhitespace,
        GitExecutableInfo executable,
        CancellationToken cancellationToken = default)
    {
        if (revision is not null && !FileHistoryStart.IsCommitId(revision))
        {
            throw new ArgumentException("That is not a commit id.", nameof(revision));
        }

        var content = revision is null
            ? await ReadWorkingFileAsync(repositoryPath, path, cancellationToken)
            : await ReadBlobAsync(repositoryPath, revision, path, executable, cancellationToken);
        if (Screen(content) is { } early)
        {
            return early;
        }

        string[] options = ignoreWhitespace ? ["-w"] : [];
        string[] at = revision is null ? [] : [revision];
        var result = await _processRunner.RunAsync(
            executable.ExecutablePath,
            repositoryPath,
            ["-c", "core.quotepath=off", "blame", "--porcelain", .. options, .. at, "--", path],
            cancellationToken,
            MaxOutputChars);

        if (result.OutputTruncated)
        {
            return BlameFile.TooLarge(null);
        }

        if (result.ExitCode != 0 && result.StandardError.Contains("no such path", StringComparison.OrdinalIgnoreCase))
        {
            return BlameFile.Missing;
        }

        result.EnsureSuccess("Git could not blame this file.");
        var blame = BlameParser.Parse(result.StandardOutput);
        return blame.Lines.Count > BlameFile.MaxLines ? BlameFile.TooLarge(blame.Lines.Count) : blame;
    }

    // Null text is a missing file; a truncated read is over the size cap.
    private static BlameFile? Screen((string? Text, bool Truncated) content) => content switch
    {
        { Text: null } => BlameFile.Missing,
        { Truncated: true } => BlameFile.TooLarge(null),
        _ when content.Text.AsSpan(0, Math.Min(content.Text.Length, BinaryProbe)).Contains('\0') => BlameFile.Binary,
        _ when LineCount(content.Text) is var lines and > BlameFile.MaxLines => BlameFile.TooLarge(lines),
        _ => null
    };

    private static int LineCount(string text) =>
        text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text[^1] == '\n' ? 0 : 1);

    private async Task<(string? Text, bool Truncated)> ReadBlobAsync(
        string repositoryPath,
        string revision,
        string path,
        GitExecutableInfo executable,
        CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(
            executable.ExecutablePath,
            repositoryPath,
            ["cat-file", "blob", $"{revision}:{path}"],
            cancellationToken,
            BlameFile.MaxBytes);
        return result.ExitCode != 0 && !result.OutputTruncated ? (null, false) : (result.StandardOutput, result.OutputTruncated);
    }

    private static async Task<(string? Text, bool Truncated)> ReadWorkingFileAsync(string repositoryPath, string path, CancellationToken cancellationToken)
    {
        var full = Path.Combine(repositoryPath, path);
        if (!File.Exists(full))
        {
            return (null, false);
        }

        if (new FileInfo(full).Length > BlameFile.MaxBytes)
        {
            return (string.Empty, true);
        }

        // Latin-1 keeps one char per byte, so a NUL byte stays a NUL char and line counting is exact.
        var bytes = await File.ReadAllBytesAsync(full, cancellationToken);
        return (System.Text.Encoding.Latin1.GetString(bytes), false);
    }
}
