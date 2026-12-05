using System.ComponentModel;

namespace GitGui.App.ViewModels;

/// <summary>
/// The window toolbar: repository picker, branch picker, fetch/pull/push, settings, the command palette, and the
/// placeholders for features that are designed but not built (their tooltips live in the view). At most one picker
/// (repository, branch or palette) is open.
/// </summary>
public sealed class ToolbarViewModel : ViewModelBase
{
    public ToolbarViewModel(
        RepositoryPickerViewModel picker,
        BranchFilterViewModel branchFilter,
        RemoteViewModel remote,
        ThemeViewModel theme,
        CommandPaletteViewModel palette)
    {
        Picker = picker;
        BranchFilter = branchFilter;
        Branches = branchFilter.Branches;
        Remote = remote;
        Theme = theme;
        Palette = palette;
        Remote.MergeCommand = Branches.Actions.Merge.ShowCommand;
        Remote.RebaseCommand = Branches.Actions.Rebase.ShowCommand;
        Picker.PropertyChanged += OnPickerChanged;
        Branches.PropertyChanged += OnPickerChanged;
        Palette.PropertyChanged += OnPickerChanged;
    }

    public RepositoryPickerViewModel Picker { get; }

    public RepositoryBarViewModel Repository => Picker.Repository;

    public BranchesViewModel Branches { get; }

    /// <summary>The branch picker's filter, create row and keyboard highlight.</summary>
    public BranchFilterViewModel BranchFilter { get; }

    public RemoteViewModel Remote { get; }

    public ThemeViewModel Theme { get; }

    /// <summary>The Settings dialog (Ctrl+,); set by the shell, which owns the overlay and the diff layout it shows.</summary>
    public SettingsViewModel? Settings { get; set; }

    /// <summary>Settings → "Identities…"; set by the shell, which owns the status bar that also uses it.</summary>
    public IdentitiesViewModel? Identities { get; set; }

    /// <summary>The command palette (Ctrl+K and the toolbar box).</summary>
    public CommandPaletteViewModel Palette { get; }

    /// <summary>Closes whichever picker is open; false when none was (so Esc can move on to the toast).</summary>
    public bool ClosePickers()
    {
        var wasOpen = Picker.IsOpen || Branches.IsOpen || Palette.IsOpen;
        Picker.IsOpen = false;
        Branches.IsOpen = false;
        Palette.IsOpen = false;
        return wasOpen;
    }

    // Opening one picker closes the other two.
    private void OnPickerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != "IsOpen" || !IsOpen(sender))
        {
            return;
        }

        if (!ReferenceEquals(sender, Picker))
        {
            Picker.IsOpen = false;
        }

        if (!ReferenceEquals(sender, Branches))
        {
            Branches.IsOpen = false;
        }

        if (!ReferenceEquals(sender, Palette))
        {
            Palette.IsOpen = false;
        }
    }

    private static bool IsOpen(object? picker) => picker switch
    {
        RepositoryPickerViewModel p => p.IsOpen,
        BranchesViewModel b => b.IsOpen,
        CommandPaletteViewModel c => c.IsOpen,
        _ => false
    };

    protected override void OnDisposed()
    {
        Picker.PropertyChanged -= OnPickerChanged;
        Branches.PropertyChanged -= OnPickerChanged;
        Palette.PropertyChanged -= OnPickerChanged;
        Picker.Dispose();
        Repository.Dispose();
        BranchFilter.Dispose();
        Branches.Dispose();
        Remote.Dispose();
        Theme.Dispose();
        Palette.Recents.Dispose();
    }
}
