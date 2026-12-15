namespace GitGui.Domain.App;

/// <summary>
/// The app's options, as the Settings dialog shows them. Every field has a default, so a file written before a field existed
/// loads with that default. New user-facing options go here, not into their own preference setter.
/// </summary>
public sealed record AppSettings
{
    public static AppSettings Default { get; } = new();

    /// <summary>Window theme.</summary>
    public ThemePreference Theme { get; init; } = ThemePreference.System;

    /// <summary>Unified or Split diffs, shared by Changes, History and Compare.</summary>
    public DiffLayout DiffLayout { get; init; } = DiffLayout.Unified;

    /// <summary>The Changes pane's flat list or folder tree ("Group by folder").</summary>
    public ChangeListLayout ChangeList { get; init; } = ChangeListLayout.List;

    /// <summary>Diffs (and blame) leave out whitespace-only changes.</summary>
    public bool IgnoreWhitespace { get; init; }

    /// <summary>The terminal Open in Terminal starts.</summary>
    public TerminalChoice Terminal { get; init; } = TerminalChoice.AutoDetect;

    /// <summary>When local changes block a branch switch, stash them, switch and re-apply them without asking.</summary>
    public bool StashBlockedSwitch { get; init; }

    /// <summary>A switch's stash takes untracked files too (the dialog's tick box, remembered).</summary>
    public bool StashUntrackedOnSwitch { get; init; } = true;

    /// <summary>The repository list at the window's left edge: expanded, a rail of initials, or hidden.</summary>
    public RepositoryListMode RepositoryList { get; init; } = RepositoryListMode.Expanded;

    /// <summary>The same settings with every out-of-range value replaced by its default (hand-edited or newer files).</summary>
    public AppSettings Normalized() => this with
    {
        Theme = Enum.IsDefined(Theme) ? Theme : ThemePreference.System,
        DiffLayout = Enum.IsDefined(DiffLayout) ? DiffLayout : DiffLayout.Unified,
        ChangeList = Enum.IsDefined(ChangeList) ? ChangeList : ChangeListLayout.List,
        Terminal = Enum.IsDefined(Terminal) ? Terminal : TerminalChoice.AutoDetect,
        RepositoryList = Enum.IsDefined(RepositoryList) ? RepositoryList : RepositoryListMode.Expanded
    };

    /// <summary>
    /// The settings a saved state holds: its <see cref="AppState.Settings"/>, or for a file written before Settings existed, the
    /// theme and layout it kept at the top level, and the File tab's Ignore whitespace. Always normalized.
    /// </summary>
    public static AppSettings From(AppState state) =>
        (state.Settings ?? new AppSettings
        {
            Theme = state.Theme ?? ThemePreference.System,
            DiffLayout = state.DiffLayout ?? DiffLayout.Unified,
            IgnoreWhitespace = state.FileHistory?.IgnoreWhitespace ?? false
        }).Normalized();
}
