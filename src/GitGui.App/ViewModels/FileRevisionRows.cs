using System.Globalization;
using GitGui.Application.FileHistory;
using GitGui.Application.History;
using GitGui.Domain.App;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>What every entry point sends to open the File tab: the file, where its list starts, and Diff or Blame (null keeps the saved view).</summary>
public sealed record FileHistoryRequest(string Path, FileHistoryStart Start, FileHistoryView? View = null);

/// <summary>A row of the File tab chosen for review; the diff and blame read it through the file history workflow.</summary>
public sealed record FileRevisionSelection(HistoryScope Scope, FileRevisionRowViewModel Row, string Title)
{
    /// <summary>The file's path in this revision (an older row may carry the path before a rename).</summary>
    public string Path => Row.File.Path;
}

/// <summary>
/// One row of the File tab: a commit that changed the file (subject, author, age, short hash, the file's status letter in
/// it, "renamed from …", the path there when it differs from the opened one), or the Uncommitted changes row on top.
/// </summary>
public sealed class FileRevisionRowViewModel
{
    private FileRevisionRowViewModel(FileRevision? revision, GitCommitFile file, string openedPath)
    {
        Revision = revision;
        File = file;
        OldPath = file.Path == openedPath ? null : file.Path;
    }

    public FileRevisionRowViewModel(FileRevision revision, string openedPath, DateTimeOffset now)
        : this(revision, revision.File, openedPath)
    {
        var commit = revision.Commit;
        Age = RelativeAge.Short(commit.AuthorDate, now);
        Tooltip = $"{commit.Subject}\n{commit.AuthorName}, {commit.AuthorDate.LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}{(commit.IsMerge ? "  ·  merge (diff against its first parent)" : string.Empty)}";
    }

    /// <summary>The Uncommitted changes row: the file's change from HEAD to the working file.</summary>
    public static FileRevisionRowViewModel Uncommitted(GitCommitFile file) =>
        new(null, file, file.Path) { Tooltip = "Staged and unstaged changes together, from HEAD to the file on disk" };

    /// <summary>The commit and the file in it, or null for the Uncommitted row.</summary>
    public FileRevision? Revision { get; }

    public GitCommitFile File { get; }

    public bool IsUncommitted => Revision is null;

    public string Subject => Revision?.Commit.Subject ?? FileHistoryText.UncommittedRow;

    public string Author => Revision?.Commit.AuthorName ?? string.Empty;

    public string Age { get; } = string.Empty;

    public string Hash => Revision is { } revision ? revision.Commit.Id[..Math.Min(7, revision.Commit.Id.Length)] : string.Empty;

    public string Tooltip { get; private init; } = string.Empty;

    public bool IsMerge => Revision?.Commit.IsMerge == true;

    public IReadOnlyList<RefPillViewModel> Refs => Revision is { } revision ? RefPillViewModel.For(revision.Commit) : [];

    public string Badge => File.State switch
    {
        GitFileState.Added or GitFileState.Untracked => "A",
        GitFileState.Deleted => "D",
        GitFileState.Renamed => "R",
        GitFileState.Copied => "C",
        _ => "M"
    };

    public bool IsAdded => File.State is GitFileState.Added or GitFileState.Copied or GitFileState.Untracked;

    public bool IsDeleted => File.State == GitFileState.Deleted;

    public bool IsRenamed => File.State == GitFileState.Renamed;

    public bool IsModified => !IsAdded && !IsDeleted && !IsRenamed;

    /// <summary>"renamed from old/Name.cs" (or "copied from …"), or null.</summary>
    public string? RenamedFrom => File.OriginalPath is { } from ? $"{(File.State == GitFileState.Copied ? "copied" : "renamed")} from {from}" : null;

    /// <summary>The file's path in this commit when it is not the opened path (rows below a rename), shown dim.</summary>
    public string? OldPath { get; }

    /// <summary>"  ·  renamed from old/Name.cs" after the author, or empty.</summary>
    public string RenameNote => RenamedFrom is { } note ? $"  ·  {note}" : string.Empty;

    /// <summary>"  ·  old/Name.cs" after the author on rows below a rename, or empty.</summary>
    public string PathNote => OldPath is { } path ? $"  ·  {path}" : string.Empty;

    /// <summary>"+3 −1" on the Uncommitted row; empty for binary files and commit rows.</summary>
    public string Counts => IsUncommitted && File.Added is { } added && File.Deleted is { } deleted ? $"+{added} −{deleted}" : string.Empty;
}

/// <summary>Builds the File tab's rows from a read and keeps the selection across reads.</summary>
public static class FileRevisionRows
{
    /// <summary>The Uncommitted row (when the file has changes) above one row per commit.</summary>
    public static IReadOnlyList<FileRevisionRowViewModel> From(FileHistoryRead read, string openedPath, DateTimeOffset now)
    {
        var rows = read.Page.Revisions.Select(revision => new FileRevisionRowViewModel(revision, openedPath, now));
        return read.Uncommitted is { } file ? [FileRevisionRowViewModel.Uncommitted(file), .. rows] : [.. rows];
    }

    /// <summary>The row for the same commit (or the Uncommitted row) as <paramref name="keep"/>, else the first row.</summary>
    public static FileRevisionRowViewModel? Keep(IReadOnlyList<FileRevisionRowViewModel> rows, FileRevisionRowViewModel? keep) =>
        rows.FirstOrDefault(row => keep is not null && row.IsUncommitted == keep.IsUncommitted && row.Revision?.Commit.Id == keep.Revision?.Commit.Id)
        ?? rows.FirstOrDefault();

    /// <summary>The row for <paramref name="commitId"/>, or null when the list does not have it.</summary>
    public static FileRevisionRowViewModel? Find(IReadOnlyList<FileRevisionRowViewModel> rows, string commitId) =>
        rows.FirstOrDefault(row => row.Revision?.Commit.Id == commitId);
}

/// <summary>The File tab's header: the tab text, the path as dim folder and bold name, where the list starts and its count.</summary>
public sealed record FileHistoryHeader(string Tab, string Folder, string Name, string Start, string Count)
{
    public static FileHistoryHeader For(FileHistoryRequest? request, string? branch, int? commits, bool hasMore) =>
        request is null
            ? new(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty)
            : new(
                FileHistoryText.Tab(request.Path),
                FileHistoryText.Folder(request.Path),
                FileHistoryText.Name(request.Path),
                FileHistoryText.Start(request.Start, branch),
                commits is { } count ? FileHistoryText.Count(count, hasMore) : string.Empty);
}

/// <summary>Wording for the File tab.</summary>
public static class FileHistoryText
{
    public const string UncommittedRow = "Uncommitted changes";

    public const string NoCommits = "This file has no commits yet.";

    public static string Failed(string? message) => $"Could not read the history: {message}";

    /// <summary>The tab: "File · GameState.cs".</summary>
    public static string Tab(string path) => $"File · {Name(path)}";

    public static string Name(string path) => path[(path.LastIndexOf('/') + 1)..];

    /// <summary>The folder with a trailing slash, or empty.</summary>
    public static string Folder(string path) => path[..(path.LastIndexOf('/') + 1)];

    /// <summary>Where the list starts: "on main" (HEAD on a branch), "on HEAD" (detached or unborn), "up to a1b2c3d".</summary>
    public static string Start(FileHistoryStart start, string? branch) =>
        start.CommitId is { } id ? $"up to {id[..Math.Min(7, id.Length)]}" : $"on {branch ?? "HEAD"}";

    /// <summary>"12 commits", "1 commit", or "Newest 1,000 commits" when Git has more.</summary>
    public static string Count(int commits, bool hasMore) =>
        hasMore ? $"Newest {commits.ToString("N0", CultureInfo.InvariantCulture)} commits"
        : commits == 1 ? "1 commit" : $"{commits.ToString("N0", CultureInfo.InvariantCulture)} commits";

    /// <summary>The diff's plain title: "src/x.cs  -  a1b2c3d" or "src/x.cs  -  uncommitted (HEAD to working file)".</summary>
    public static string Title(FileRevisionRowViewModel row) =>
        $"{row.File.Path}  -  {(row.IsUncommitted ? "uncommitted (HEAD to working file)" : row.Hash)}";
}
