namespace GitGui.Domain.App;

/// <summary>What the File tab's main pane shows for the selected revision.</summary>
public enum FileHistoryView
{
    Diff,
    Blame
}

/// <summary>The File tab's saved choices: Diff or Blame, and blame's Ignore whitespace (<c>-w</c>).</summary>
public sealed record FileHistoryOptions(FileHistoryView View, bool IgnoreWhitespace)
{
    public static FileHistoryOptions Default { get; } = new(FileHistoryView.Diff, false);
}
