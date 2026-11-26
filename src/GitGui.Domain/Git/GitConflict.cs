namespace GitGui.Domain.Git;

/// <summary>A piece of a conflicted file: lines both sides agree on, or a conflict region.</summary>
public abstract record ConflictChunk;

/// <summary>Lines outside any conflict, without their line endings.</summary>
public sealed record ContextChunk(IReadOnlyList<string> Lines) : ConflictChunk;

/// <summary>
/// One conflict region, numbered from 1: the current side (Git's stage 2, "ours"), the base and the incoming side
/// (stage 3, "theirs"). Lines carry no line endings.
/// </summary>
public sealed record ConflictRegion(int Index, IReadOnlyList<string> Ours, IReadOnlyList<string> Base, IReadOnlyList<string> Theirs) : ConflictChunk
{
    /// <summary>The lines a quick pick puts in the result.</summary>
    public IReadOnlyList<string> Lines(RegionChoice choice) => choice switch
    {
        RegionChoice.Current => Ours,
        RegionChoice.Incoming => Theirs,
        RegionChoice.Both => [.. Ours, .. Theirs],
        RegionChoice.BothIncomingFirst => [.. Theirs, .. Ours],
        _ => []
    };
}

/// <summary>A conflicted file split into chunks; <see cref="EndsWithNewline"/> says whether its last line ended with one.</summary>
public sealed record ConflictDocument(IReadOnlyList<ConflictChunk> Chunks, bool EndsWithNewline)
{
    public IEnumerable<ConflictRegion> Regions => Chunks.OfType<ConflictRegion>();

    public int RegionCount => Chunks.Count(chunk => chunk is ConflictRegion);
}

/// <summary>How a region was settled. <see cref="Edited"/> means the result was typed or changed by hand.</summary>
public enum RegionChoice
{
    Current,
    Incoming,
    Both,
    BothIncomingFirst,
    Edited
}

/// <summary>The labels written after the markers of a region left open by Save (for example "CURRENT main").</summary>
public sealed record ConflictMarkerLabels(string Ours, string Base, string Theirs);

/// <summary>Whether the working file still holds the conflict Git wrote.</summary>
public enum ConflictMatch
{
    /// <summary>The working file's conflict, read side by side, is the one the editor shows.</summary>
    Matches,

    /// <summary>The working file was changed after Git wrote the conflict (or its markers are broken).</summary>
    Edited,

    /// <summary>The working file has no conflict markers left.</summary>
    NoMarkers
}

/// <summary>How a working file's bytes are encoded. Only these can be edited in the conflict editor.</summary>
public enum ConflictEncoding
{
    Utf8,
    Utf8Bom,
    Utf16LeBom,
    Utf16BeBom,

    /// <summary>Not valid UTF-8 and no UTF-16 byte order mark.</summary>
    Unsupported
}

/// <summary>What the conflict editor can do with a conflicted file.</summary>
public enum ConflictFileKind
{
    /// <summary>A text conflict the editor shows region by region.</summary>
    Text,

    /// <summary>The working file has no conflict markers left (resolved elsewhere, by hand or by rerere).</summary>
    NoMarkers,

    /// <summary>One side deleted the file, or the path is no longer conflicted.</summary>
    NotEditable,

    Binary,
    TooLarge,

    /// <summary>A <c>filter</c> attribute (for example Git LFS) is set, so the stages are not the file's text.</summary>
    Filtered,

    /// <summary>Not UTF-8 and no UTF-16 byte order mark.</summary>
    Encoding,

    Symlink,
    Submodule,

    /// <summary>Git is older than <see cref="GitConflictSupport.EditorMinimum"/>.</summary>
    OldGit
}

/// <summary>
/// The working file as the editor read it: <see cref="Hash"/> identifies its bytes for the stale check before a write.
/// <see cref="Saved"/> holds one result per region (null = still open) when the file is the conflict with some regions
/// saved by the editor (<see cref="ConflictRecovery"/>); null otherwise.
/// </summary>
public sealed record ConflictWorkingFile(string Hash, ConflictEncoding Encoding, string LineEnding, bool EditedSinceConflict, IReadOnlyList<string?>? Saved = null);

/// <summary>A conflicted file as the editor reads it. <see cref="Document"/> is set for <see cref="ConflictFileKind.Text"/>.</summary>
public sealed record ConflictFile(string Path, ConflictFileKind Kind, ConflictDocument? Document, ConflictWorkingFile Working);

/// <summary>A whole side of a conflict, as <c>git checkout --ours|--theirs</c> takes it.</summary>
public enum ConflictSide
{
    Ours,
    Theirs
}

public enum ConflictWriteResult
{
    Written,

    /// <summary>The working file no longer has the bytes the editor read; nothing was written.</summary>
    ChangedOnDisk
}

/// <summary>Conflict editor features that depend on the Git version. A version that cannot be read is assumed new enough.</summary>
public static class GitConflictSupport
{
    /// <summary><c>git merge-file --object-id</c> arrived in Git 2.43.</summary>
    public static GitVersion EditorMinimum { get; } = new(2, 43, 0);

    /// <summary>Files larger than this, or with more lines or regions than the caps, are not shown in the editor.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    public const int MaxLines = 20_000;

    public const int MaxRegions = 500;

    public static bool CanEdit(string? versionText) =>
        GitVersion.TryParse(versionText) is not { } found || found.CompareTo(EditorMinimum) >= 0;
}
