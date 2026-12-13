using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitGui.App.Views;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests.Support;

/// <summary>
/// Opens the real <see cref="MainWindow"/> over <see cref="FakeGit"/> on the headless platform and drives it
/// the way a user would: clicks at a control's centre, typed text, key gestures. Must run inside an
/// <c>[AvaloniaFact]</c> so everything happens on the UI thread.
/// </summary>
internal sealed class UiDriver : IDisposable
{
    private UiDriver(Ui ui, MainWindow window)
    {
        Ui = ui;
        Window = window;
    }

    public Ui Ui { get; }

    public FakeGit Git => Ui.H.Git;

    public MainWindow Window { get; }

    /// <summary>Shows the window after <paramref name="arrange"/> has set up the fake, then waits for startup to settle.</summary>
    /// <remarks>
    /// The repository list starts hidden, so the panes keep the widths the layout tests measure; pass
    /// <paramref name="repositoryList"/> to show it expanded.
    /// </remarks>
    public static async Task<UiDriver> StartAsync(Action<FakeGit>? arrange = null, double width = 1440, double height = 860, bool repositoryList = false)
    {
        BindingErrors.Clear();
        var ui = new Ui(keepUiContext: true);
        arrange?.Invoke(ui.H.Git);
        var mode = repositoryList ? GitGui.Domain.App.RepositoryListMode.Expanded : GitGui.Domain.App.RepositoryListMode.Hidden;
        var state = ui.H.Git.State;
        ui.H.Git.State = state with { Settings = GitGui.Domain.App.AppSettings.From(state) with { RepositoryList = mode } };
        ui.Repositories.Mode.Apply(mode);
        var window = new MainWindow(ui.Shell) { Width = width, Height = height };
        window.Show();
        var driver = new UiDriver(ui, window);
        await driver.SettleAsync();
        return driver;
    }

    /// <summary>Runs queued UI work and lets fire-and-forget view-model work finish.</summary>
    public async Task SettleAsync()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }

        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Waits for <paramref name="condition"/>; a timeout reports the window's last status message.</summary>
    public async Task UntilAsync(Func<bool> condition, int timeoutMilliseconds = 3000)
    {
        try
        {
            await Ui.UntilAsync(() =>
            {
                Dispatcher.UIThread.RunJobs();
                return condition();
            }, timeoutMilliseconds);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException(
                $"Condition was not met in time. Status: \"{Ui.State.Message}\" busy={Ui.State.IsBusy} details: {Ui.State.Details}");
        }
    }

    /// <summary>Renders the window in <paramref name="theme"/> and writes artifacts/ui-snapshots/&lt;name&gt;.png.</summary>
    public string Render(string name, ThemeVariant theme) => RenderWindow(Window, name, theme);

    /// <summary>Renders any shown window, e.g. a style gallery built in a test.</summary>
    public static string RenderWindow(Window window, string name, ThemeVariant theme)
    {
        Avalonia.Application.Current!.RequestedThemeVariant = theme;
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame was rendered.");
        var path = Path.Combine(SnapshotDirectory(), $"{name}-{theme.Key.ToString()!.ToLowerInvariant()}.png");
        frame.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        return path;
    }

    public T Find<T>(string automationName) where T : Control =>
        FindAll<T>(automationName).SingleOrDefault()
        ?? throw new InvalidOperationException($"No visible {typeof(T).Name} named \"{automationName}\".");

    /// <summary>Searches the window and any open popup (popups render in their own visual root).</summary>
    public IEnumerable<T> FindAll<T>(string automationName) where T : Control =>
        Window.GetVisualDescendants()
            .Concat(Window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Popup>()
                .Where(popup => popup.IsOpen && popup.Child is not null)
                .SelectMany(popup => popup.Child!.GetSelfAndVisualDescendants()))
            .Distinct()
            .OfType<T>()
            .Where(control => control.IsEffectivelyVisible && AutomationProperties.GetName(control) == automationName);

    public Task ClickAsync(Control control) => ClickAsync(control, RawInputModifiers.None);

    /// <summary>Clicks the middle of <paramref name="control"/> holding <paramref name="modifiers"/> (Shift, Control), with either button.</summary>
    public async Task ClickAsync(Control control, RawInputModifiers modifiers, MouseButton button = MouseButton.Left)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)
            ?? throw new InvalidOperationException($"{control.GetType().Name} is not in the window.");
        Window.MouseDown(centre, button, modifiers);
        Window.MouseUp(centre, button, modifiers);
        await SettleAsync();
    }

    public Task ClickAsync(string automationName) => ClickAsync(Find<Control>(automationName));

    /// <summary>Runs an item of an open menu as clicking it would, then closes the menu.</summary>
    public async Task ChooseAsync(string automationName)
    {
        var item = Find<MenuItem>(automationName);
        Assert.True(item.IsEffectivelyEnabled, $"{automationName} is disabled.");
        item.Command!.Execute(item.CommandParameter);
        item.GetLogicalAncestors().OfType<MenuBase>().FirstOrDefault()?.Close();
        await SettleAsync();
    }

    /// <summary>Opens the repository list's row for the open clone, so its worktrees show.</summary>
    public Task UnfoldOpenCloneAsync(string clone = "ledger-service") => ClickAsync($"Worktrees of {clone}");

    /// <summary>Moves the pointer over the middle of <paramref name="control"/>, revealing hover-only actions.</summary>
    public async Task HoverAsync(Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)
            ?? throw new InvalidOperationException($"{control.GetType().Name} is not in the window.");
        Window.MouseMove(centre);
        await SettleAsync();
    }

    /// <summary>Focuses <paramref name="control"/> and types into it as keyboard text input.</summary>
    public async Task TypeAsync(Control control, string text)
    {
        control.Focus();
        Window.KeyTextInput(text);
        await SettleAsync();
    }

    public async Task PressAsync(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        Window.KeyPressQwerty(PhysicalKeyFor(key), modifiers);
        Window.KeyReleaseQwerty(PhysicalKeyFor(key), modifiers);
        await SettleAsync();
    }

    public void Dispose() => Window.Close();

    private static PhysicalKey PhysicalKeyFor(Key key) => key switch
    {
        Key.Enter => PhysicalKey.Enter,
        Key.Escape => PhysicalKey.Escape,
        Key.Back => PhysicalKey.Backspace,
        Key.F1 => PhysicalKey.F1,
        Key.F5 => PhysicalKey.F5,
        Key.F8 => PhysicalKey.F8,
        Key.F10 => PhysicalKey.F10,
        Key.Apps => PhysicalKey.ContextMenu,
        Key.Tab => PhysicalKey.Tab,
        Key.Space => PhysicalKey.Space,
        Key.OemComma => PhysicalKey.Comma,
        Key.Up => PhysicalKey.ArrowUp,
        Key.Down => PhysicalKey.ArrowDown,
        Key.Left => PhysicalKey.ArrowLeft,
        Key.Right => PhysicalKey.ArrowRight,
        >= Key.A and <= Key.Z => PhysicalKey.A + (key - Key.A),
        >= Key.D0 and <= Key.D9 => PhysicalKey.Digit0 + (key - Key.D0),
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Add a mapping for this key."),
    };

    private static string SnapshotDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "GitGui.sln")))
        {
            directory = directory.Parent;
        }

        var root = directory?.FullName ?? throw new InvalidOperationException("UI tests need a source checkout containing GitGui.sln.");
        return Directory.CreateDirectory(Path.Combine(root, "artifacts", "ui-snapshots")).FullName;
    }
}
