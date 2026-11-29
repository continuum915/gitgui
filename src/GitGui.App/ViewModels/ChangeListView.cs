using System.Globalization;
using System.Windows.Input;

namespace GitGui.App.ViewModels;

/// <summary>
/// What one section of the Changes pane (Staged or Changes) shows: every file in it, the ones the filter lets through,
/// and the rows (in the tree view, with folder rows). Rebuilt whenever the files, the filter or the view change.
/// </summary>
public sealed class ChangeListView
{
    private ChangeListView(ChangeSection section, IReadOnlyList<ChangeEntryViewModel> all, IReadOnlyList<ChangeEntryViewModel> shown, IReadOnlyList<object> rows)
    {
        Section = section;
        All = all;
        Shown = shown;
        Rows = rows;
    }

    public static ChangeListView Empty(ChangeSection section) => new(section, [], [], []);

    public ChangeSection Section { get; }

    /// <summary>Every file in the section, filtered or not.</summary>
    public IReadOnlyList<ChangeEntryViewModel> All { get; }

    /// <summary>The files the filter lets through (all of them without a filter).</summary>
    public IReadOnlyList<ChangeEntryViewModel> Shown { get; }

    /// <summary>The list's rows: files, plus folders in the tree view. Files in closed folders are left out.</summary>
    public IReadOnlyList<object> Rows { get; }

    /// <summary>The file rows, in the order they are listed.</summary>
    public IEnumerable<ChangeEntryViewModel> Files => Rows.OfType<ChangeEntryViewModel>();

    public bool HasShown => Shown.Count > 0;

    /// <summary>"No … files match the filter": the section has files but the filter hides them all.</summary>
    public bool ShowsFilterNote => All.Count > 0 && Shown.Count == 0;

    /// <summary>The header's count: "12", or "3 of 12" while the filter hides some.</summary>
    public string CountText => Shown.Count == All.Count
        ? All.Count.ToString(CultureInfo.InvariantCulture)
        : string.Create(CultureInfo.InvariantCulture, $"{Shown.Count} of {All.Count}");

    /// <summary>The header button's tooltip: "Stage all", or "Stage the 3 shown files" while the filter hides some.</summary>
    public string AllTooltip
    {
        get
        {
            var verb = Section == ChangeSection.Staged ? "Unstage" : "Stage";
            return Shown.Count == All.Count ? $"{verb} all"
                : Shown.Count == 1 ? $"{verb} the 1 shown file"
                : string.Create(CultureInfo.InvariantCulture, $"{verb} the {Shown.Count} shown files");
        }
    }

    public ChangeFolderViewModel? Folder(string path) => Rows.OfType<ChangeFolderViewModel>().FirstOrDefault(folder => folder.Path == path);

    /// <param name="all">The section's files.</param>
    /// <param name="options">The filter, the view, and which folders are closed.</param>
    /// <param name="folderAction">Stage or Unstage for a folder row.</param>
    public static ChangeListView Build(ChangeSection section, IReadOnlyList<ChangeEntryViewModel> all, ChangeListOptionsViewModel options, ICommand folderAction)
    {
        var shown = options.IsFiltering ? all.Where(options.Filter.Matches).ToArray() : all;
        var rows = options.IsTree
            ? ChangeTree.Rows(
                shown,
                path => options.IsCollapsed(section, path),
                folder => new ChangeFolderViewModel
                {
                    Path = folder.Path,
                    Name = folder.Name,
                    Depth = folder.Depth,
                    Section = section,
                    Paths = folder.Paths,
                    IsExpanded = !options.IsCollapsed(section, folder.Path),
                    Command = folderAction,
                    ToggleCommand = options.ToggleFolderCommand
                })
            : shown.ToArray<object>();
        return new ChangeListView(section, all, shown, rows);
    }
}
