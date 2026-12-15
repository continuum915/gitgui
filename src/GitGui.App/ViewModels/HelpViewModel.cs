using System.Reflection;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Input;

namespace GitGui.App.ViewModels;

/// <summary>One shortcut in the Keyboard shortcuts dialog: the keys as the user presses them, and what they do.</summary>
public sealed record ShortcutRow(string Keys, string Action);

/// <summary>A titled group of shortcuts (General, Views, Conflicts…).</summary>
public sealed record ShortcutGroup(string Title, IReadOnlyList<ShortcutRow> Rows);

/// <summary>The Keyboard shortcuts dialog's body.</summary>
public sealed record ShortcutsBody(IReadOnlyList<ShortcutGroup> Groups);

/// <summary>One fact in the About dialog ("Git", "2.47.1").</summary>
public sealed record AboutRow(string Label, string Value);

/// <summary>The About dialog's body.</summary>
public sealed record AboutBody(IReadOnlyList<AboutRow> Rows);

/// <summary>Help → Keyboard shortcuts (F1) and About, each a dialog over the shared overlay.</summary>
public sealed class HelpViewModel
{
    public const string AppName = "Git GUI";

    private readonly OverlayViewModel _overlay;
    private readonly RepositoryBarViewModel _repository;

    public HelpViewModel(OverlayViewModel overlay, RepositoryBarViewModel repository)
    {
        _overlay = overlay;
        _repository = repository;
        ShowShortcutsCommand = new RelayCommand(() => _ = _overlay.ShowAsync(ShortcutsDialog()));
        ShowAboutCommand = new RelayCommand(() => _ = _overlay.ShowAsync(AboutDialog()));
    }

    public IRelayCommand ShowShortcutsCommand { get; }

    public IRelayCommand ShowAboutCommand { get; }

    /// <summary>
    /// Every shortcut the app has, by where it works. The window-wide ones must match MainWindow's key bindings
    /// (a UI test checks that each binding is listed).
    /// </summary>
    public static IReadOnlyList<ShortcutGroup> Shortcuts { get; } =
    [
        new("General",
        [
            new("Ctrl+K", "Command palette: go to a file, branch or command"),
            new("F5", "Refresh"),
            new("Ctrl+B", "Show or hide the sidebar"),
            new("Ctrl+Shift+B", "Show or hide the repository list"),
            new("Ctrl+E", "Filter the repository list"),
            new("Ctrl+Shift+E", "Open the repository folder in Explorer"),
            new("Ctrl+Shift+T", "Open a terminal in the repository folder"),
            new("Ctrl+,", "Settings"),
            new("F1", "Keyboard shortcuts"),
            new("Esc", "Close the dialog, picker or message"),
            new("Alt", "Menu bar (then the underlined letter)")
        ]),
        new("Views",
        [
            new("Ctrl+1", "Changes"),
            new("Ctrl+2", "History"),
            new("Ctrl+3", "Compare"),
            new("Ctrl+4", "File history, while a file is open"),
            new("Alt+B", "Diff or blame, in File history")
        ]),
        new("Changes and commit",
        [
            new("Shift+Click / Ctrl+Click", "Select several files (Ctrl+A: all of them)"),
            new("Space / Enter", "Stage or unstage the selected files"),
            new("Ctrl+Enter", "Commit, from the message box")
        ]),
        new("Conflicts",
        [
            new("F8", "Next conflict"),
            new("Shift+F8", "Previous conflict"),
            new("Alt+1 … Alt+4", "Take current, incoming, both, or both with incoming first"),
            new("Ctrl+S", "Save the file")
        ]),
        new("Edit branch commits",
        [
            new("Alt+Up / Alt+Down", "Move the selected commit"),
            new("P R E S F D", "Pick, reword, edit, squash, fixup or drop the selected commit")
        ])
    ];

    /// <summary>The About dialog's facts: app version, the Git in use (once a repository is open), .NET and Windows versions.</summary>
    public IReadOnlyList<AboutRow> AboutRows()
    {
        var assembly = typeof(HelpViewModel).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";
        return
        [
            new("Version", version.Split('+')[0]),
            new("Git", _repository.GitDescription ?? "Shown once a repository is open"),
            new(".NET", RuntimeInformation.FrameworkDescription),
            new("System", RuntimeInformation.OSDescription)
        ];
    }

    private static DialogViewModel ShortcutsDialog()
    {
        var dialog = new DialogViewModel("Keyboard shortcuts") { Body = new ShortcutsBody(Shortcuts), Width = 600 };
        dialog.AddButton("Close", "close", DialogButtonKind.Primary);
        return dialog;
    }

    private DialogViewModel AboutDialog()
    {
        var dialog = new DialogViewModel($"About {AppName}")
        {
            Subtitle = "A graphical Git client. It runs Git itself and never stores passwords.",
            Body = new AboutBody(AboutRows())
        };
        dialog.AddButton("Close", "close", DialogButtonKind.Primary);
        return dialog;
    }
}
