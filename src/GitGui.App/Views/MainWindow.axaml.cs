using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;

namespace GitGui.App.Views;

/// <summary>Window plumbing only: startup order, focus refresh, theme application and lifetime.</summary>
public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private readonly PaneSizer _panes;
    private WindowState _stateBeforeMinimized = WindowState.Normal;

    // Keep the XAML loader/design-time entry point; construction is delegated to the composition root.
    public MainWindow() : this(CompositionRoot.CreateMainWindowViewModel())
    {
    }

    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        Width = Screens.Primary is { } screen ? WindowSize.InitialWidth(screen.WorkingArea.Width / screen.Scaling) : Width;
        _viewModel = viewModel;
        DataContext = _viewModel;
        Opened += OnOpened;
        Activated += (_, _) =>
        {
            RestoreIfMinimized();
            _viewModel.Activated();
        };
        Closed += (_, _) => _viewModel.Dispose();
        _viewModel.Overlay.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OverlayViewModel.IsOpen) && _viewModel.Overlay.IsOpen)
            {
                OnDialogOpened();
            }
        };
        // The OS draws its window buttons over the title bar: on the right (146 px kept free), or macOS traffic lights on the left.
        if (OperatingSystem.IsMacOS())
        {
            TitleContent.Margin = new Avalonia.Thickness(78, 0, 10, 0);
        }

        _viewModel.Menu.TextEditor = new FocusedTextEditor(this);
        _viewModel.Menu.ExitRequested += (_, _) => Close();
        MainMenu.AddHandler(MenuItem.SubmenuOpenedEvent, OnSubmenuOpened);

        _panes = new PaneSizer(Panes, _viewModel);
        _panes.Apply();
        _viewModel.Toolbar.Theme.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ThemeViewModel.Variant) && Avalonia.Application.Current is { } app)
            {
                app.RequestedThemeVariant = _viewModel.Toolbar.Theme.Variant;
            }
        };
    }

    // With the title bar drawn by the app (ExtendClientAreaToDecorationsHint), Windows activates a minimized window from
    // its taskbar button without restoring it, so it is restored here, to the state it had before it was minimized.
    private void RestoreIfMinimized()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = _stateBeforeMinimized;
        }
    }

    protected override void OnPropertyChanged(Avalonia.AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty && change is { NewValue: WindowState.Minimized, OldValue: WindowState before })
        {
            _stateBeforeMinimized = before;
        }
    }

    // Opening a dialog closes any popup (design §7) and takes focus off the panes, so typing goes nowhere behind it.
    private void OnDialogOpened()
    {
        MainMenu.Close();
        foreach (var popup in this.GetVisualDescendants().OfType<Popup>())
        {
            // SetCurrentValue, not IsOpen = false: a local value would replace the popup's binding (a menu item's
            // submenu, a view model's IsOpen), and that popup would never open again.
            popup.SetCurrentValue(Popup.IsOpenProperty, false);
        }

        Scrim.Focus();
    }

    // A menu reads its labels, check marks, disabled reasons and lists (recent repositories) again as it opens.
    private static void OnSubmenuOpened(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (e.Source is MenuItem { DataContext: MenuEntry entry })
        {
            entry.Refresh();
        }
    }

    private void Scrim_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, Scrim))
        {
            _viewModel.Overlay.DismissCommand.Execute(null);
        }
    }

    // Preferences load first (the theme is visible at once, and the diff layout comes from the same read), and the read
    // finishes before startup records a selection.
    private async void OnOpened(object? sender, EventArgs e)
    {
        PlatformKeys.Adapt(this); // Ctrl shortcuts become Cmd on macOS
        try
        {
            var loaded = await _viewModel.Toolbar.Theme.LoadAsync();
            _viewModel.Workspace.Diff.Layout.Apply(loaded.Settings.DiffLayout);
            _viewModel.Workspace.Changes.Options.Apply(loaded.Settings.ChangeList);
            _viewModel.Workspace.Diff.Whitespace.Apply(loaded.Settings.IgnoreWhitespace);
            _viewModel.Toolbar.Repository.Folder.Terminal.Apply(loaded.Settings.Terminal);
            _viewModel.Sidebar.Apply(loaded.SidebarHidden);
            _viewModel.Workspace.Panes.Apply(loaded.PaneWidths);
            _viewModel.Toolbar.Palette.Recents.Apply(loaded.RecentCommands);
            _viewModel.Toolbar.Branches.Actions.Merge.Apply(loaded.MergeMode);
            _viewModel.Toolbar.Branches.Actions.CherryPick.Apply(loaded.CherryPickSourceLine);
            _viewModel.Workspace.Changes.ConflictEditor.Layout.Apply(loaded.ConflictLayout);
            _viewModel.Workspace.Modes.Blame.Options.Apply(loaded.FileHistory);
            _panes.Apply();
        }
        catch (Exception exception)
        {
            _viewModel.Status.Report(exception);
        }

        _viewModel.Toolbar.Repository.StartCommand.Execute(null);
    }
}
