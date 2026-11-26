using GitGui.Application.History;
using GitGui.Domain.App;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The palette's ways into the File tab: "File history of current file" and
/// "Blame current file" (the file the main pane shows), and a Files section of every file tracked at HEAD, shown only once
/// the filter has text, top 20 matches. Choosing a file opens its history from HEAD with the working file.
/// </summary>
public static class PaletteFiles
{
    public const string Section = "Files";

    /// <summary>The Files section shows at most this many matches.</summary>
    public const int FilteredLimit = 20;

    public const string NoFile = "Select a file first";

    public static void Attach(CommandPaletteViewModel palette, WorkspaceViewModel workspace)
    {
        var tracked = new TrackedFiles(workspace.FileHistory.Reader);
        palette.AddSource(new PaletteSource(() => Files(tracked.Paths, workspace.File))
        {
            Load = tracked.LoadAsync,
            EmptyFilterLimit = 0,
            FilteredLimit = FilteredLimit
        });
    }

    /// <summary>"History: src/x.cs" for each tracked file.</summary>
    public static IEnumerable<PaletteItem> Files(IReadOnlyList<string> paths, FileHistoryEntry entry) =>
        paths.Select(path => new PaletteItem(Section, $"History: {path}", entry.OpenCommand)
        {
            Parameter = new FileHistoryRequest(path, FileHistoryStart.Head),
            IsPath = true,
            Aliases = ["file history", "blame"]
        });

    /// <summary>The current file's history and blame, dimmed with "Select a file first" when the main pane shows none.</summary>
    public static IEnumerable<PaletteItem> Commands(WorkspaceViewModel workspace)
    {
        var current = Current(workspace);
        yield return new PaletteItem("Commands", "File history of current file", workspace.File.OpenCommand)
        {
            Parameter = current is null ? null : current with { View = FileHistoryView.Diff },
            Reason = () => current is null ? NoFile : null,
            Detail = current?.Path,
            Aliases = ["log --follow", "file log", "history of file"],
            RecentKey = "File history of current file"
        };
        yield return new PaletteItem("Commands", "Blame current file", workspace.File.OpenCommand)
        {
            Parameter = current is null ? null : current with { View = FileHistoryView.Blame },
            Reason = () => current is null ? NoFile : null,
            Detail = current?.Path,
            Aliases = ["annotate", "who changed", "git blame"],
            RecentKey = "Blame current file"
        };
    }

    // The diff's file and its start; in the File tab, the open file.
    private static FileHistoryRequest? Current(WorkspaceViewModel workspace) =>
        workspace.IsFile ? workspace.FileHistory.Request : workspace.Diff.Header?.HistoryRequest;

    /// <summary>Every file tracked at HEAD, read when the palette opens.</summary>
    private sealed class TrackedFiles(FileHistoryReader reader)
    {
        public IReadOnlyList<string> Paths { get; private set; } = [];

        public async Task LoadAsync()
        {
            Paths = reader.Workflow.CurrentScope is { } scope
                && await reader.Workflow.LoadTrackedFilesAsync(scope) is { Status: HistoryStatus.Loaded, Value: { } paths }
                    ? paths
                    : [];
        }
    }
}
