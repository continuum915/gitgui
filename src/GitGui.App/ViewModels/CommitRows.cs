using System.Globalization;
using GitGui.App.Graph;
using GitGui.Application.History;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>A commit file chosen for review; the diff pane loads it through the history workflow.</summary>
public sealed record CommitFileSelection(CommitFileRequest Request, string Title);

/// <summary>How long ago something happened, for history rows ("2h") and the commit header ("2 hours ago").</summary>
public static class RelativeAge
{
    /// <summary>Compact: "now", "5m", "2h", "3d", "4w", "5mo", "2y".</summary>
    public static string Short(DateTimeOffset when, DateTimeOffset now) => Describe(when, now) switch
    {
        null => "now",
        var (count, unit) => $"{count}{ShortUnit(unit)}"
    };

    /// <summary>In words: "just now", "1 minute ago", "3 days ago".</summary>
    public static string Long(DateTimeOffset when, DateTimeOffset now) => Describe(when, now) switch
    {
        null => "just now",
        var (count, unit) => $"{count} {unit}{(count == 1 ? string.Empty : "s")} ago"
    };

    // Future dates (clock skew) count as now.
    private static (long Count, string Unit)? Describe(DateTimeOffset when, DateTimeOffset now)
    {
        var age = now - when;
        return age.TotalMinutes switch
        {
            < 1 => null,
            < 60 => ((long)age.TotalMinutes, "minute"),
            < 60 * 24 => ((long)age.TotalHours, "hour"),
            < 60 * 24 * 7 => ((long)age.TotalDays, "day"),
            < 60 * 24 * 30 => ((long)(age.TotalDays / 7), "week"),
            < 60 * 24 * 365 => ((long)(age.TotalDays / 30), "month"),
            _ => ((long)(age.TotalDays / 365), "year")
        };
    }

    private static string ShortUnit(string unit) => unit switch
    {
        "minute" => "m",
        "hour" => "h",
        "day" => "d",
        "week" => "w",
        "month" => "mo",
        _ => "y"
    };
}

/// <summary>A branch or tag pill on a history row or the commit header.</summary>
public sealed record RefPillViewModel(string Text, GitRefKind Kind, bool IsCurrent)
{
    public bool IsLocal => Kind == GitRefKind.LocalBranch;

    public bool IsRemote => Kind == GitRefKind.RemoteBranch;

    public bool IsTag => Kind == GitRefKind.Tag;

    /// <summary>The checked-out branch first, then local branches, remote branches and tags.</summary>
    public static IReadOnlyList<RefPillViewModel> For(GitCommitSummary commit) =>
        commit.Refs
            .OrderByDescending(r => r.IsHead)
            .ThenBy(r => r.Kind)
            .Select(r => new RefPillViewModel(r.Kind == GitRefKind.Tag ? $"◆ {r.Name}" : r.Name, r.Kind, r.IsHead))
            .ToArray();
}

/// <summary>One line of the history list: graph slot, refs and subject, author, age and short hash.</summary>
public sealed class CommitRowViewModel
{
    public CommitRowViewModel(GitCommitSummary summary, DateTimeOffset now)
    {
        Summary = summary;
        Refs = RefPillViewModel.For(summary);
        Age = RelativeAge.Short(summary.AuthorDate, now);
        Tooltip = $"{summary.Subject}\n{summary.AuthorName}, {summary.AuthorDate.LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}{(summary.IsMerge ? "  ·  merge" : string.Empty)}";
    }

    public GitCommitSummary Summary { get; }

    public string Subject => Summary.Subject;

    public string Author => Summary.AuthorName;

    public string Hash => Summary.Id[..Math.Min(7, Summary.Id.Length)];

    public string Age { get; }

    public string Tooltip { get; }

    public IReadOnlyList<RefPillViewModel> Refs { get; }

    public bool HasRefs => Refs.Count > 0;

    /// <summary>This row's piece of the lane graph; the dot is filled when the commit has refs.</summary>
    public GraphRow? Graph { get; init; }
}

/// <summary>One changed file within the selected commit: status letter, name, folder and line counts.</summary>
public sealed class CommitFileRowViewModel
{
    public CommitFileRowViewModel(GitCommitFile file)
    {
        File = file;
        var slash = file.Path.LastIndexOf('/');
        Name = file.Path[(slash + 1)..];
        Folder = slash < 0 ? string.Empty : file.Path[..slash];
    }

    public GitCommitFile File { get; }

    public string Path => File.Path;

    public string Name { get; }

    public string Folder { get; }

    public string Badge => File.State switch
    {
        GitFileState.Added => "A",
        GitFileState.Deleted => "D",
        GitFileState.Renamed => "R",
        GitFileState.Copied => "C",
        _ => "M"
    };

    public bool IsModified => File.State == GitFileState.Modified;

    public bool IsAdded => File.State is GitFileState.Added or GitFileState.Copied;

    public bool IsDeleted => File.State == GitFileState.Deleted;

    public bool IsRenamed => File.State == GitFileState.Renamed;

    /// <summary>The full path, or "old → new" for a rename or copy.</summary>
    public string Tooltip => File.OriginalPath is { } original ? $"{original} → {File.Path}" : File.Path;

    public string AddedText => $"+{File.Added}";

    public string DeletedText => $"−{File.Deleted}";

    /// <summary>False for binary files, whose line counts Git does not report.</summary>
    public bool HasCounts => File.Added is not null && File.Deleted is not null;
}
