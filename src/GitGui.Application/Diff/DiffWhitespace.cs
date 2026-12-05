namespace GitGui.Application.Diff;

/// <summary>
/// Whether diffs shown to the user ignore whitespace (<c>git diff --ignore-all-space</c>). One instance is shared by the
/// services that read diffs for display; the Settings → Diffs option sets it. Hunk staging never reads it: its patches
/// are built from the full diff.
/// </summary>
public sealed class DiffWhitespace
{
    private volatile bool _ignore;

    public bool Ignore
    {
        get => _ignore;
        set => _ignore = value;
    }

    /// <summary>The extra diff argument, if any.</summary>
    public static IReadOnlyList<string> Arguments(DiffWhitespace? whitespace) =>
        whitespace?.Ignore == true ? ["--ignore-all-space"] : [];
}
