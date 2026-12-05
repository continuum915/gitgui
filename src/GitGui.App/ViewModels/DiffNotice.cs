namespace GitGui.App.ViewModels;

/// <summary>The line above a loaded text diff: why it is short, empty, or why hunk staging is off; null when nothing needs saying.</summary>
internal static class DiffNotice
{
    public static string? For(DiffDocument document, bool ignoresWhitespace, bool stagingOff) =>
        document.Truncated ? $"Showing the first {DiffLines.MaxLines:N0} lines."
        : !document.HasRows && ignoresWhitespace ? "Only whitespace changed. Ignore whitespace is on (Settings → Diffs)."
        : !document.HasRows ? "No content changes (only the file mode or name changed)."
        : stagingOff ? "Staging hunks and lines is off while Ignore whitespace is on (Settings → Diffs). Stage the whole file, or turn it off."
        : null;
}
