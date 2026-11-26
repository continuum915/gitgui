using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.App.Syntax;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// One line of a blamed file: the gutter (on a run's first line the short hash, author and age; on later lines only the
/// band), the age stripe and the code. Lines of the same commit share <see cref="IsHighlighted"/> while one is hovered.
/// </summary>
public sealed partial class BlameRowViewModel(BlameLine line, BlameCommit commit, string text) : ObservableObject
{
    [ObservableProperty]
    private bool _isHighlighted;

    public BlameLine Line { get; } = line;

    public BlameCommit Commit { get; } = commit;

    public string Number => Line.Number.ToString(CultureInfo.InvariantCulture);

    public string Text { get; } = text;

    public IReadOnlyList<SyntaxSpan> Spans { get; init; } = [];

    /// <summary>The first line of a run: it carries the hash, author and age.</summary>
    public bool IsRunStart { get; init; }

    public bool IsUncommitted => Commit.IsUncommitted;

    /// <summary>"a1b2c3d", or "Not committed yet" for the working file's own lines.</summary>
    public string Hash => IsUncommitted ? BlameText.NotCommitted : Commit.Id[..Math.Min(7, Commit.Id.Length)];

    public string Author => IsUncommitted ? string.Empty : Commit.Author;

    public string Age { get; init; } = string.Empty;

    /// <summary>How much of the Accent the stripe shows: 1 for the newest commit in the file, 0 for the oldest (Text3).</summary>
    public double Freshness { get; init; } = 1;

    public string Tooltip => IsUncommitted
        ? "Not committed yet: this line differs from HEAD"
        : $"{Commit.Summary}\n{Commit.Author}, {Commit.AuthorTime.LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}\n{Commit.Id}";

    public string HashName => $"Blame commit {Hash} at line {Number}";

    /// <summary>The run's commands, for its hash and menu (a menu is its own popup, so it reaches them through the row).</summary>
    public BlameActions? Actions { get; init; }

    /// <summary>Blame the parent's tooltip: what it does, or why it is dimmed.</summary>
    public string ParentTooltip => BlameActions.ParentTooltip(this);
}

/// <summary>Builds the blame rows (pure): runs, age ranks and syntax colouring carried from line to line.</summary>
public static class BlameRows
{
    public static IReadOnlyList<BlameRowViewModel> Build(BlameFile file, string path, DateTimeOffset now, BlameActions? actions = null)
    {
        var language = SyntaxLanguages.FromPath(path);
        var texts = file.Text.Split('\n');
        var ranks = BlameRuns.AgeRanks(file.Commits.Values);
        var count = ranks.Count == 0 ? 1 : ranks.Values.Max() + 1;
        var starts = BlameRuns.Of(file.Lines).Select(run => run.Start).ToHashSet();
        var carry = SyntaxCarry.None;
        var rows = new List<BlameRowViewModel>(file.Lines.Count);
        foreach (var line in file.Lines)
        {
            var commit = file.Commits[line.CommitId];
            var text = line.Number - 1 < texts.Length ? texts[line.Number - 1] : string.Empty;
            rows.Add(new BlameRowViewModel(line, commit, text)
            {
                Spans = SyntaxHighlighter.Tokenize(language, text, ref carry),
                IsRunStart = starts.Contains(line.Number),
                Age = commit.IsUncommitted ? string.Empty : RelativeAge.Short(commit.AuthorTime, now),
                Freshness = 1 - BlameRuns.Age(ranks[commit.Id], count),
                Actions = actions
            });
        }

        return rows;
    }
}

/// <summary>Wording for the blame view.</summary>
public static class BlameText
{
    public const string NotCommitted = "Not committed yet";

    public const string Binary = "Blame isn't shown for binary files.";

    public const string Refused = "Git could not blame this file";

    public const string AddedHere = "This commit added these lines";

    public static string TooLarge(int? lines) => lines is { } count
        ? $"This file is too large to blame here ({count.ToString("N0", CultureInfo.InvariantCulture)} lines)."
        : "This file is too large to blame here (over 2 MB).";

    public static string Missing(string path, string revision) => $"{path} isn't in {revision}.";

    /// <summary>"a1b2c3d", or "the working file".</summary>
    public static string Revision(string? commitId) => commitId is null ? "the working file" : commitId[..Math.Min(7, commitId.Length)];

    public static string Message(BlameFile file, string path, string? commitId) => file.Kind switch
    {
        BlameFileKind.Binary => Binary,
        BlameFileKind.TooLarge => TooLarge(file.LineCount),
        BlameFileKind.Missing => Missing(path, Revision(commitId)),
        _ => string.Empty
    };
}

/// <summary>What one blame shows: a commit's file (or the working file) at a path, and the line to scroll to.</summary>
public sealed record BlameTarget(string? CommitId, string Path, string Label, int Line = 1);

/// <summary>
/// Blame the parent's back stack: the root is the selected row's revision; each step back is a commit's parent. Kept until
/// another row or file is chosen. The breadcrumb reads "HEAD › a1b2c3d^".
/// </summary>
public sealed class BlameTrail
{
    private readonly List<BlameTarget> _steps = [];

    public BlameTarget? Current => _steps.Count == 0 ? null : _steps[^1];

    public bool CanGoBack => _steps.Count > 1;

    public string Breadcrumb => _steps.Count > 1 ? string.Join(" › ", _steps.Select(step => step.Label)) : string.Empty;

    public void Reset(BlameTarget root)
    {
        _steps.Clear();
        _steps.Add(root);
    }

    public void Push(BlameTarget step) => _steps.Add(step);

    public BlameTarget? Back()
    {
        if (CanGoBack)
        {
            _steps.RemoveAt(_steps.Count - 1);
        }

        return Current;
    }
}

/// <summary>Commit blames never change, so the last 20 are kept per (commit, path, options) for the tab's lifetime.</summary>
public sealed class BlameCache
{
    public const int Size = 20;

    private readonly List<((string Commit, string Path, bool Whitespace) Key, BlameFile File)> _entries = [];

    public BlameFile? Find(string commit, string path, bool whitespace)
    {
        var index = _entries.FindIndex(entry => entry.Key == (commit, path, whitespace));
        if (index < 0)
        {
            return null;
        }

        var hit = _entries[index];
        _entries.RemoveAt(index);
        _entries.Add(hit);
        return hit.File;
    }

    public void Add(string commit, string path, bool whitespace, BlameFile file)
    {
        _entries.RemoveAll(entry => entry.Key == (commit, path, whitespace));
        _entries.Add(((commit, path, whitespace), file));
        if (_entries.Count > Size)
        {
            _entries.RemoveAt(0);
        }
    }

    public int Count => _entries.Count;
}
