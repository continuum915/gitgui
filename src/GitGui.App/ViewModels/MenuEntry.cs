using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.App.Commands;

namespace GitGui.App.ViewModels;

/// <summary>
/// One row of the menu bar: a command, a submenu or a separator. Labels, visibility, check marks, disabled reasons and
/// dynamic children are read again by <see cref="Refresh"/>, which the view runs each time a menu opens. The command is
/// the same object the palette, toolbar or shortcut runs, wrapped so it is ignored while a dialog is open.
/// </summary>
public sealed class MenuEntry : ObservableObject
{
    public const string SeparatorHeader = "-";

    private readonly Func<string> _header;
    private readonly GatedCommand? _command;
    private readonly MenuEntryOptions _options;

    private MenuEntry(Func<string> header, GatedCommand? command, MenuEntryOptions options)
    {
        _header = header;
        _command = command;
        _options = options;
        Gesture = options.Gesture is { } gesture ? KeyGesture.Parse(gesture) : null;
        Items = new ObservableCollection<MenuEntry>(options.Items ?? options.Children?.Invoke() ?? []);
    }

    /// <summary>The label; an underscore marks the access key (Alt+letter).</summary>
    public string Header => _header();

    /// <summary>The label without its access-key marker, for screen readers and tests.</summary>
    public string Name => Header.Replace("__", "\0", StringComparison.Ordinal).Replace("_", string.Empty, StringComparison.Ordinal).Replace('\0', '_');

    public ICommand? Command => _command;

    public object? CommandParameter => _options.Parameter;

    /// <summary>The shortcut shown at the right of the row ("Ctrl+Shift+T"). Display only: the window owns the key binding.</summary>
    public KeyGesture? Gesture { get; }

    public string? GestureText => _options.Gesture;

    public bool IsVisible => _options.Visible?.Invoke() ?? true;

    public bool IsCheckable => _options.Checked is not null;

    public bool IsChecked => _options.Checked?.Invoke() ?? false;

    /// <summary>Why the row is disabled (its tooltip), or null.</summary>
    public string? Reason => _command is { } command && !command.CanExecute(CommandParameter) ? _options.Reason?.Invoke() : null;

    public bool IsSeparator => Header == SeparatorHeader;

    public ObservableCollection<MenuEntry> Items { get; }

    public static MenuEntry Run(string header, ICommand command, OverlayViewModel overlay, string? gesture = null, Func<string?>? reason = null,
        Func<bool>? visible = null, Func<bool>? isChecked = null, object? parameter = null) =>
        Run(() => header, command, overlay, gesture, reason, visible, isChecked, parameter);

    public static MenuEntry Run(Func<string> header, ICommand command, OverlayViewModel overlay, string? gesture = null, Func<string?>? reason = null,
        Func<bool>? visible = null, Func<bool>? isChecked = null, object? parameter = null) =>
        new(header, new GatedCommand(command, () => overlay.IsOpen), new MenuEntryOptions
        {
            Parameter = parameter, Gesture = gesture, Visible = visible, Checked = isChecked, Reason = reason
        });

    /// <summary>A row of a list that is rebuilt on each open (recent repositories): it shares one gated command, so rebuilding subscribes nothing new.</summary>
    public static MenuEntry Shared(string header, GatedCommand command, object parameter) =>
        new(() => header, command, new MenuEntryOptions { Parameter = parameter });

    public static MenuEntry Submenu(string header, params MenuEntry[] items) => new(() => header, null, new MenuEntryOptions { Items = items });

    public static MenuEntry Submenu(string header, Func<IEnumerable<MenuEntry>> children, Func<bool>? visible = null) =>
        new(() => header, null, new MenuEntryOptions { Visible = visible, Children = children });

    public static MenuEntry Separator(Func<bool>? visible = null) => new(() => SeparatorHeader, null, new MenuEntryOptions { Visible = visible });

    /// <summary>Reads every label, state and dynamic list again, down the tree.</summary>
    public void Refresh()
    {
        if (_options.Children is { } children)
        {
            Items.Clear();
            foreach (var child in children())
            {
                Items.Add(child);
            }
        }

        foreach (var item in Items)
        {
            item.Refresh();
        }

        _command?.RaiseCanExecuteChanged();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>The entry at <paramref name="path"/> of names below this one (tests and lookups), or null.</summary>
    public MenuEntry? Find(params string[] path)
    {
        var entry = this;
        foreach (var name in path)
        {
            entry = entry.Items.FirstOrDefault(item => item.Name == name);
            if (entry is null)
            {
                return null;
            }
        }

        return entry;
    }
}

/// <summary>A menu row's optional parts: what is read again on each open, and its fixed parameter and shortcut text.</summary>
internal sealed record MenuEntryOptions
{
    public object? Parameter { get; init; }

    public string? Gesture { get; init; }

    public Func<bool>? Visible { get; init; }

    public Func<bool>? Checked { get; init; }

    public Func<string?>? Reason { get; init; }

    /// <summary>Fixed children.</summary>
    public IEnumerable<MenuEntry>? Items { get; init; }

    /// <summary>Children rebuilt on each open (recent repositories).</summary>
    public Func<IEnumerable<MenuEntry>>? Children { get; init; }
}
