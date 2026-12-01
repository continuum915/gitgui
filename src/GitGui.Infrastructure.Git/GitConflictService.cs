using System.Security.Cryptography;
using System.Text;
using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// The built-in merge tool's Git side. The regions come from the index
/// stages, re-merged with <c>git merge-file -p --diff3 --marker-size=32 --object-id</c>, so the user's conflict style,
/// marker size and language don't matter. The working file is read as bytes for the stale check, its encoding and its
/// line ending, and to tell whether it was edited after Git wrote the conflict.
/// </summary>
public sealed class GitConflictService : IGitConflictService
{
    private const string SymlinkMode = "120000";
    private const string SubmoduleMode = "160000";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly IGitProcessRunner _processRunner;

    public GitConflictService(IGitProcessRunner processRunner)
    {
        _processRunner = processRunner;
    }

    public async Task<ConflictFile> ReadAsync(string repositoryPath, string relativePath, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var bytes = await ReadWorkingAsync(repositoryPath, relativePath, cancellationToken);
        var file = new ConflictFile(relativePath, ConflictFileKind.NotEditable, null, new ConflictWorkingFile(Hash(bytes), ConflictEncoding.Utf8, "\n", false));
        if (!GitConflictSupport.CanEdit(executable.Version))
        {
            return file with { Kind = ConflictFileKind.OldGit };
        }

        var stages = await StagesAsync(repositoryPath, relativePath, executable, cancellationToken);
        var blocked = StageKind(stages) ?? await FilterKindAsync(repositoryPath, relativePath, executable, cancellationToken) ?? WorkingKind(bytes);
        if (blocked is { } kind)
        {
            return file with { Kind = kind };
        }

        var encoding = ConflictFileText.Detect(bytes);
        var working = ConflictFileText.Decode(bytes!, encoding)!;
        file = file with { Working = file.Working with { Encoding = encoding, LineEnding = ConflictMerge.DominantLineEnding(working) } };
        var merged = await MergeAsync(repositoryPath, stages, executable, cancellationToken);
        return merged.Kind is { } mergeKind ? file with { Kind = mergeKind } : Describe(file, ConflictText.Parse(merged.Text!), working);
    }

    public async Task<ConflictWriteResult> WriteAsync(
        string repositoryPath, string relativePath, string text, ConflictEncoding encoding, string expectedHash, bool overwrite, CancellationToken cancellationToken = default)
    {
        var full = Path.GetFullPath(relativePath, repositoryPath);
        if (!overwrite && Hash(await ReadWorkingAsync(repositoryPath, relativePath, cancellationToken)) != expectedHash)
        {
            return ConflictWriteResult.ChangedOnDisk;
        }

        var temporary = Path.Combine(Path.GetDirectoryName(full)!, $".{Path.GetFileName(full)}.gitgui-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, ConflictFileText.Encode(text, encoding), cancellationToken);
            File.Move(temporary, full, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }

        return ConflictWriteResult.Written;
    }

    public async Task TakeSideAsync(string repositoryPath, string relativePath, ConflictSide side, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        var result = await _processRunner.RunAsync(executable.ExecutablePath, repositoryPath,
            ["--literal-pathspecs", "checkout", side == ConflictSide.Ours ? "--ours" : "--theirs", "--", relativePath], cancellationToken);
        result.EnsureSuccess($"Could not take the {(side == ConflictSide.Ours ? "left (git --ours)" : "right (git --theirs)")} version of '{relativePath}'.");
    }

    /// <summary>The working file's identity for the stale check; empty when it does not exist.</summary>
    public static string Hash(byte[]? bytes) => bytes is null ? string.Empty : Convert.ToHexString(SHA256.HashData(bytes));

    private static ConflictFile Describe(ConflictFile file, ConflictDocument document, string working)
    {
        var lines = document.Chunks.Sum(chunk => chunk switch
        {
            ContextChunk context => context.Lines.Count,
            ConflictRegion region => region.Ours.Count + region.Base.Count + region.Theirs.Count + 4,
            _ => 0
        });
        if (lines > GitConflictSupport.MaxLines || document.RegionCount > GitConflictSupport.MaxRegions)
        {
            return file with { Kind = ConflictFileKind.TooLarge };
        }

        // Untouched first (it accepts Git's coarser regions), then a file the editor saved with some regions settled.
        var match = ConflictText.Match(working, document);
        var saved = match == ConflictMatch.Matches ? null : ConflictRecovery.Recover(working, document);
        if (document.RegionCount == 0 || (match == ConflictMatch.NoMarkers && saved is null))
        {
            return file with { Kind = ConflictFileKind.NoMarkers };
        }

        var edited = match != ConflictMatch.Matches && saved is null;
        return file with { Kind = ConflictFileKind.Text, Document = document, Working = file.Working with { EditedSinceConflict = edited, Saved = saved } };
    }

    private static async Task<byte[]?> ReadWorkingAsync(string repositoryPath, string relativePath, CancellationToken cancellationToken)
    {
        var full = Path.GetFullPath(relativePath, repositoryPath);
        return File.Exists(full) ? await File.ReadAllBytesAsync(full, cancellationToken) : null;
    }

    /// <summary>Stage number → (mode, object id), from <c>git ls-files -u</c>.</summary>
    private async Task<IReadOnlyDictionary<int, (string Mode, string Id)>> StagesAsync(
        string repositoryPath, string relativePath, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(executable.ExecutablePath, repositoryPath,
            ["--literal-pathspecs", "ls-files", "-u", "-z", "--", relativePath], cancellationToken);
        result.EnsureSuccess("Unable to read the conflict's versions.");
        return result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('\t', 2)[0].Split(' '))
            .Where(parts => parts.Length == 3 && int.TryParse(parts[2], out _))
            .ToDictionary(parts => int.Parse(parts[2]), parts => (parts[0], parts[1]));
    }

    private static ConflictFileKind? StageKind(IReadOnlyDictionary<int, (string Mode, string Id)> stages)
    {
        if (!stages.TryGetValue(2, out var ours) || !stages.TryGetValue(3, out var theirs))
        {
            return ConflictFileKind.NotEditable;
        }

        var modes = new[] { ours.Mode, theirs.Mode };
        return modes.Contains(SubmoduleMode) ? ConflictFileKind.Submodule
            : modes.Contains(SymlinkMode) ? ConflictFileKind.Symlink
            : null;
    }

    private async Task<ConflictFileKind?> FilterKindAsync(string repositoryPath, string relativePath, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(executable.ExecutablePath, repositoryPath, ["check-attr", "-z", "filter", "--", relativePath], cancellationToken);
        result.EnsureSuccess("Unable to read the file's attributes.");
        var parts = result.StandardOutput.Split('\0');
        return parts.Length >= 3 && parts[2] is not ("unspecified" or "unset" or "") ? ConflictFileKind.Filtered : null;
    }

    private static ConflictFileKind? WorkingKind(byte[]? bytes) => bytes switch
    {
        null => ConflictFileKind.NotEditable,
        { Length: > GitConflictSupport.MaxBytes } => ConflictFileKind.TooLarge,
        _ when ConflictFileText.Detect(bytes) == ConflictEncoding.Unsupported => ConflictFileKind.Encoding,
        _ => null
    };

    /// <summary>The app's own merge of the three stages; an add/add conflict merges against the empty blob.</summary>
    private async Task<(string? Text, ConflictFileKind? Kind)> MergeAsync(
        string repositoryPath, IReadOnlyDictionary<int, (string Mode, string Id)> stages, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var baseId = stages.TryGetValue(1, out var stage) ? stage.Id : await EmptyBlobAsync(repositoryPath, executable, cancellationToken);
        var result = await _processRunner.RunBytesAsync(executable.ExecutablePath, repositoryPath, MergeArguments(stages[2].Id, baseId, stages[3].Id), null, cancellationToken);
        if (result.ExitCode > 127)
        {
            return result.StandardError.Contains("binary", StringComparison.OrdinalIgnoreCase)
                ? (null, ConflictFileKind.Binary)
                : throw new GitCommandException("Unable to merge the conflict's versions.", new GitCommandResult(result.ExitCode, string.Empty, result.StandardError));
        }

        try
        {
            return (StrictUtf8.GetString(result.Output).TrimStart('﻿'), null);
        }
        catch (DecoderFallbackException)
        {
            return (null, ConflictFileKind.Encoding);
        }
    }

    public static IReadOnlyList<string> MergeArguments(string oursId, string baseId, string theirsId) =>
    [
        "merge-file", "-p", "--diff3", $"--marker-size={ConflictText.MarkerSize}",
        "-L", ConflictText.OursLabel, "-L", ConflictText.BaseLabel, "-L", ConflictText.TheirsLabel,
        "--object-id", oursId, baseId, theirsId
    ];

    private async Task<string> EmptyBlobAsync(string repositoryPath, GitExecutableInfo executable, CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunBytesAsync(executable.ExecutablePath, repositoryPath, ["hash-object", "-w", "--stdin"], [], cancellationToken);
        if (result.ExitCode != 0)
        {
            throw new GitCommandException("Unable to write the empty base.", new GitCommandResult(result.ExitCode, string.Empty, result.StandardError));
        }

        return Encoding.ASCII.GetString(result.Output).Trim();
    }
}
