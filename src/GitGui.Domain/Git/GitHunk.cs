namespace GitGui.Domain.Git;

/// <summary>What to do with one hunk: stage it, unstage it, or discard it from the working tree.</summary>
public enum HunkAction
{
    /// <summary>Apply a working-tree hunk to the index.</summary>
    Stage,

    /// <summary>Take a staged hunk back out of the index.</summary>
    Unstage,

    /// <summary>Reverse a working-tree hunk in the file on disk.</summary>
    Discard
}

/// <summary>
/// One hunk of <paramref name="Path"/>, found again in a fresh diff by its <paramref name="Lines"/> (the lines below the
/// "@@" header as shown, without line endings). <paramref name="OldStart"/> only picks between identical hunks.
/// </summary>
public sealed record GitHunkRequest(string Path, HunkAction Action, int OldStart, IReadOnlyList<string> Lines)
{
    /// <summary>Indices into <see cref="Lines"/> of the + and - lines to apply; null applies the whole hunk.</summary>
    public IReadOnlyList<int>? Selected { get; init; }
}

public enum HunkApplyResult
{
    Applied,

    /// <summary>The file changed since the diff was shown: no hunk with these lines. Nothing was applied.</summary>
    NotFound,

    /// <summary>The file's diff cannot be applied hunk by hunk (binary, new, deleted, renamed, mode change, submodule).</summary>
    Unsupported
}

/// <summary>A Git run whose standard output is kept as bytes, exactly as Git wrote them.</summary>
public sealed record GitBytesResult(int ExitCode, byte[] Output, string StandardError)
{
    public void EnsureSuccess(string message)
    {
        if (ExitCode != 0)
        {
            throw new GitCommandException(message, new GitCommandResult(ExitCode, string.Empty, StandardError));
        }
    }
}
