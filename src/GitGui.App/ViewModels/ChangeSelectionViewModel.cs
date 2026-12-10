namespace GitGui.App.ViewModels;

/// <summary>
/// The Changes pane's selection: one file (in the Conflicts or Changes list, or in Staged) or one folder row, the
/// primary row. Choosing a file raises <see cref="Selected"/> with its diff; choosing a folder keeps the diff that was
/// showing. Shift and Ctrl add rows of the same list (<see cref="Rows"/>); the primary row stays the one the diff shows.
/// </summary>
public sealed class ChangeSelectionViewModel : ViewModelBase
{
    private ChangeEntryViewModel? _working;
    private ChangeEntryViewModel? _staged;
    private ChangeFolderViewModel? _folder;
    private IReadOnlyList<object> _workingRows = [];
    private IReadOnlyList<object> _stagedRows = [];
    private bool _rebuilding;

    /// <summary>Raised with the comparison of a file the user (or code) selected.</summary>
    public event EventHandler<ComparisonSelection>? Selected;

    /// <summary>The selected conflicted or unstaged file.</summary>
    public ChangeEntryViewModel? Working
    {
        get => _working;
        set => Choose(ref _working, value);
    }

    /// <summary>The selected staged file.</summary>
    public ChangeEntryViewModel? Staged
    {
        get => _staged;
        set => Choose(ref _staged, value);
    }

    /// <summary>The selected file in either list.</summary>
    public ChangeEntryViewModel? File => _working ?? _staged;

    /// <summary>The Changes list's selected row: a file (as <see cref="Working"/>) or a folder.</summary>
    public object? WorkingRow
    {
        get => _folder is { Section: ChangeSection.Working } folder ? folder : _working;
        set => ChooseRow(value, ChangeSection.Working);
    }

    /// <summary>The Staged list's selected row: a file (as <see cref="Staged"/>) or a folder.</summary>
    public object? StagedRow
    {
        get => _folder is { Section: ChangeSection.Staged } folder ? folder : _staged;
        set => ChooseRow(value, ChangeSection.Staged);
    }

    public ChangeFolderViewModel? Folder => _folder;

    /// <summary>A folder row is selected: the lists' File history and Blame are off (they act on a file).</summary>
    public bool IsFolderSelected => _folder is not null;

    /// <summary>More than one row is selected: File history and Blame are off, Stage and Unstage take them all.</summary>
    public bool IsMultiple => Section is { } section && Rows(section).Count > 1;

    /// <summary>One file row is selected: File history and Blame in the lists' menus can act on it.</summary>
    public bool IsOneFile => File is not null && !IsFolderSelected && !IsMultiple;

    /// <summary>The Changes list menu's item: "Stage", or "Stage 3 files" when the selection holds several files.</summary>
    public string StageLabel => Label("Stage", ChangeSection.Working);

    /// <summary>The Staged list menu's item: "Unstage", or "Unstage 3 files" when the selection holds several files.</summary>
    public string UnstageLabel => Label("Unstage", ChangeSection.Staged);

    /// <summary>The list the primary row is in, or null when nothing is selected.</summary>
    public ChangeSection? Section => _folder?.Section ?? File?.Section;

    /// <summary>
    /// The rows selected in <paramref name="section"/>'s list: what the list last reported, when it holds the primary row;
    /// else the primary row alone; empty when the selection is in another list.
    /// </summary>
    public IReadOnlyList<object> Rows(ChangeSection section)
    {
        object? primary = _folder is not null ? _folder : File;
        if (primary is null || Section != section)
        {
            return [];
        }

        var rows = section switch { ChangeSection.Staged => _stagedRows, ChangeSection.Working => _workingRows, _ => [] };
        return rows.Contains(primary) ? rows : [primary];
    }

    /// <summary>The distinct files the selected rows in <paramref name="section"/> stand for: a folder gives the shown files inside it.</summary>
    public IReadOnlyList<string> Paths(ChangeSection section) =>
        [.. Rows(section).SelectMany(row => row is ChangeFolderViewModel folder ? folder.Paths : [((ChangeEntryViewModel)row).Path]).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// The list's selected rows after a Shift or Ctrl click (the list keeps the primary row in step itself). An empty
    /// report, and anything reported while the rows are replaced, is ignored: the lists clear themselves then.
    /// </summary>
    public void Report(ChangeSection section, IReadOnlyList<object> rows)
    {
        if (_rebuilding || rows.Count == 0)
        {
            return;
        }

        SetRows(section, rows);
        RaiseRows();
    }

    /// <summary>Selects a file (or nothing) without raising <see cref="Selected"/>; the caller shows its diff.</summary>
    public void Reset(ChangeEntryViewModel? file) => Assign(file, null);

    /// <summary>
    /// Replaces the lists, then selects the same folder, or the same file followed by path, in the new rows. The lists
    /// clear their selection while their items change; those writes are taken as they come and then overwritten. Other
    /// selected rows still shown (same list, same path) stay selected; when the primary row is no longer in its list
    /// (a filter hid it) the first of them takes its place.
    /// </summary>
    public void Rebuild(Action replace, Func<ChangeEntryViewModel?, ChangeEntryViewModel?> follow, Func<ChangeFolderViewModel, ChangeFolderViewModel?> folder, Func<ChangeSection, IReadOnlyList<object>> shown)
    {
        var (previous, previousFolder, section) = (File, _folder, Section);
        var keys = section is { } before ? Rows(before).Select(Key).ToHashSet() : [];
        _rebuilding = true;
        try
        {
            replace();
            IReadOnlyList<object> kept = section is ChangeSection.Working or ChangeSection.Staged ? [.. shown(section.Value).Where(row => keys.Contains(Key(row)))] : [];
            Assign(previousFolder is null ? follow(previous) : null, previousFolder is null ? null : folder(previousFolder));
            if (kept.Count > 0 && Section != section)
            {
                Assign(kept[0] as ChangeEntryViewModel, kept[0] as ChangeFolderViewModel);
            }

            if (Section == section && kept.Count > 0)
            {
                SetRows(section!.Value, kept);
            }
        }
        finally
        {
            _rebuilding = false;
        }

        RaiseRows();
    }

    private string Label(string verb, ChangeSection section) =>
        Paths(section).Count is var count and > 1 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{verb} {count} files") : verb;

    private void RaiseRows()
    {
        foreach (var name in new[] { nameof(IsMultiple), nameof(IsOneFile), nameof(StageLabel), nameof(UnstageLabel) })
        {
            Raise(name);
        }
    }

    // A row's identity across rebuilds: folders and files are matched by path, never with each other.
    private static (bool Folder, string Path) Key(object row) =>
        row is ChangeFolderViewModel folder ? (true, folder.Path) : (false, ((ChangeEntryViewModel)row).Path);

    private void SetRows(ChangeSection section, IReadOnlyList<object> rows)
    {
        if (section == ChangeSection.Staged)
        {
            _stagedRows = rows;
        }
        else
        {
            _workingRows = rows;
        }
    }

    private void Assign(ChangeEntryViewModel? file, ChangeFolderViewModel? folder)
    {
        var staged = file is { Section: ChangeSection.Staged };
        (_working, _staged, _folder) = (staged ? null : file, staged ? file : null, folder);
        foreach (var name in new[] { nameof(Working), nameof(Staged), nameof(File), nameof(WorkingRow), nameof(StagedRow), nameof(Folder), nameof(IsFolderSelected), nameof(Section) })
        {
            Raise(name);
        }

        RaiseRows();
    }

    // Choosing a file clears the other list's selection and any folder.
    private void Choose(ref ChangeEntryViewModel? field, ChangeEntryViewModel? value)
    {
        if (_rebuilding || ReferenceEquals(field, value))
        {
            field = value;
            return;
        }

        if (value is null)
        {
            field = null;
            Assign(File, _folder);
            return;
        }

        Assign(value, null);
        Selected?.Invoke(this, value.Comparison);
    }

    // A list clearing its selection while the folder selected in it stays is ignored, except while the rows are being
    // replaced: the list reads the row straight back and must not get the old folder, which it no longer lists.
    private void ChooseRow(object? value, ChangeSection section)
    {
        if (_rebuilding && value is null && _folder?.Section == section)
        {
            _folder = null;
        }

        if (value is ChangeFolderViewModel folder)
        {
            if (!_rebuilding && !ReferenceEquals(_folder, folder))
            {
                Assign(null, folder);
            }
        }
        else if (_rebuilding || value is not null || _folder?.Section != section)
        {
            if (section == ChangeSection.Staged)
            {
                Staged = value as ChangeEntryViewModel;
            }
            else
            {
                Working = value as ChangeEntryViewModel;
            }
        }
    }
}
