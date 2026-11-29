using System.Windows.Input;

namespace GitGui.App.ViewModels;

/// <summary>A folder row in the Changes pane's tree view. Rebuilt with the list, so it is immutable.</summary>
public sealed class ChangeFolderViewModel
{
    /// <summary>The folder's full path in the repository, e.g. "src/App/Views".</summary>
    public required string Path { get; init; }

    /// <summary>The shown name: the folder, or several folders joined ("src/App") when they hold nothing else.</summary>
    public required string Name { get; init; }

    public required int Depth { get; init; }

    public required ChangeSection Section { get; init; }

    /// <summary>The shown files inside the folder (at any depth): what its Stage or Unstage acts on.</summary>
    public required IReadOnlyList<string> Paths { get; init; }

    public required bool IsExpanded { get; init; }

    /// <summary>Stages (Changes) or unstages (Staged) every file in <see cref="Paths"/>; the parameter is the folder.</summary>
    public ICommand? Command { get; init; }

    /// <summary>Opens or closes the folder; the parameter is the folder.</summary>
    public ICommand? ToggleCommand { get; init; }

    public double Indent => Depth * ChangeTree.IndentStep;

    public int Count => Paths.Count;

    public bool IsCollapsed => !IsExpanded;

    public string ActionLabel => Section == ChangeSection.Staged ? "Unstage folder" : "Stage folder";

    public string ActionName => $"{ActionLabel} {Path}";

    public bool IsStagedSide => Section == ChangeSection.Staged;

    public bool IsWorkingSide => Section == ChangeSection.Working;

    public string Tooltip => Count == 1 ? $"{Path}/  (1 file)" : $"{Path}/  ({Count} files)";

    public string ToggleName => (IsExpanded ? "Collapse " : "Expand ") + Path;
}

/// <summary>Lays changed files out as a folder tree for one section. Pure and presentation-only.</summary>
public static class ChangeTree
{
    public const double IndentStep = 14;

    /// <summary>A file's extra indent, past its folder row's expand arrow, so it lines up with the folder icon.</summary>
    public const double FileOffset = 16;

    /// <summary>
    /// The rows to show: folders first (by name), then the folder's files (by name); a chain of folders that hold only one
    /// folder is shown as one row. A collapsed folder hides its contents. Sets each listed file's tree position.
    /// </summary>
    /// <param name="folder">Makes a folder row from its path, shown name, depth and the files inside it.</param>
    /// <param name="isCollapsed">Whether the folder with this path is closed.</param>
    public static IReadOnlyList<object> Rows(
        IReadOnlyList<ChangeEntryViewModel> entries,
        Func<string, bool> isCollapsed,
        Func<(string Path, string Name, int Depth, IReadOnlyList<string> Paths), ChangeFolderViewModel> folder)
    {
        var root = new Node(string.Empty);
        foreach (var entry in entries)
        {
            var node = root;
            foreach (var part in entry.Folder.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                node = node.Child(part);
            }

            node.Files.Add(entry);
        }

        var rows = new List<object>();
        Emit(root, 0, rows, isCollapsed, folder);
        return rows;
    }

    private static void Emit(
        Node node,
        int depth,
        List<object> rows,
        Func<string, bool> isCollapsed,
        Func<(string Path, string Name, int Depth, IReadOnlyList<string> Paths), ChangeFolderViewModel> folder)
    {
        foreach (var child in Sorted(node.Children.Values, child => child.Name))
        {
            var end = child;
            var name = child.Name;
            while (end.Files.Count == 0 && end.Children.Count == 1)
            {
                end = end.Children.Values.Single();
                name += "/" + end.Name;
            }

            rows.Add(folder((end.Path, name, depth, end.AllPaths().ToArray())));
            if (!isCollapsed(end.Path))
            {
                Emit(end, depth + 1, rows, isCollapsed, folder);
            }
        }

        foreach (var file in Sorted(node.Files, file => file.Name))
        {
            file.InTree = true;
            file.Depth = depth;
            rows.Add(file);
        }
    }

    private static IEnumerable<T> Sorted<T>(IEnumerable<T> items, Func<T, string> name) =>
        items.OrderBy(name, StringComparer.OrdinalIgnoreCase).ThenBy(name, StringComparer.Ordinal);

    private sealed class Node(string path)
    {
        public string Path { get; } = path;

        public string Name => Path[(Path.LastIndexOf('/') + 1)..];

        public Dictionary<string, Node> Children { get; } = new(StringComparer.Ordinal);

        public List<ChangeEntryViewModel> Files { get; } = [];

        public Node Child(string part)
        {
            if (!Children.TryGetValue(part, out var child))
            {
                child = new Node(Path.Length == 0 ? part : Path + "/" + part);
                Children.Add(part, child);
            }

            return child;
        }

        public IEnumerable<string> AllPaths() =>
            Sorted(Children.Values, child => child.Name).SelectMany(child => child.AllPaths()).Concat(Sorted(Files, file => file.Name).Select(file => file.Path));
    }
}
