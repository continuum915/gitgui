namespace GitGui.App.ViewModels;

/// <summary>
/// The Changes pane's selection: one file (in the Conflicts or Changes list, or in Staged) or one folder row. Choosing a
/// file raises <see cref="Selected"/> with its diff; choosing a folder keeps the diff that was showing.
/// </summary>
public sealed class ChangeSelectionViewModel : ViewModelBase
{
    private ChangeEntryViewModel? _working;
    private ChangeEntryViewModel? _staged;
    private ChangeFolderViewModel? _folder;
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

    /// <summary>Selects a file (or nothing) without raising <see cref="Selected"/>; the caller shows its diff.</summary>
    public void Reset(ChangeEntryViewModel? file) => Assign(file, null);

    /// <summary>
    /// Replaces the lists, then selects the same folder, or the same file followed by path, in the new rows. The lists
    /// clear their selection while their items change; those writes are taken as they come and then overwritten.
    /// </summary>
    public void Rebuild(Action replace, Func<ChangeEntryViewModel?, ChangeEntryViewModel?> follow, Func<ChangeFolderViewModel, ChangeFolderViewModel?> folder)
    {
        var (previous, previousFolder) = (File, _folder);
        _rebuilding = true;
        try
        {
            replace();
            Assign(previousFolder is null ? follow(previous) : null, previousFolder is null ? null : folder(previousFolder));
        }
        finally
        {
            _rebuilding = false;
        }
    }

    private void Assign(ChangeEntryViewModel? file, ChangeFolderViewModel? folder)
    {
        var staged = file is { Section: ChangeSection.Staged };
        (_working, _staged, _folder) = (staged ? null : file, staged ? file : null, folder);
        foreach (var name in new[] { nameof(Working), nameof(Staged), nameof(File), nameof(WorkingRow), nameof(StagedRow), nameof(Folder), nameof(IsFolderSelected) })
        {
            Raise(name);
        }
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
