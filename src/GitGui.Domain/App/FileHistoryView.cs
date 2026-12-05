namespace GitGui.Domain.App;

/// <summary>What the File tab's main pane shows for the selected revision.</summary>
public enum FileHistoryView
{
    Diff,
    Blame
}

/// <summary>
/// The File tab's saved choice of Diff or Blame. <see cref="IgnoreWhitespace"/> is legacy: Ignore whitespace now lives in
/// <see cref="AppSettings"/>, and this field is only read to migrate older files (saves write false).
/// </summary>
public sealed record FileHistoryOptions(FileHistoryView View, bool IgnoreWhitespace)
{
    public static FileHistoryOptions Default { get; } = new(FileHistoryView.Diff, false);
}
