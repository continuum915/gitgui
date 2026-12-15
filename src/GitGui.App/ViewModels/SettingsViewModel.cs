using CommunityToolkit.Mvvm.Input;

namespace GitGui.App.ViewModels;

/// <summary>The Settings dialog's pages, in the order their tabs are shown.</summary>
public enum SettingsPage
{
    General,
    Changes,
    Diffs,
    Identities
}

/// <summary>One tab along the top of the Settings dialog.</summary>
public sealed class SettingsTab : ViewModelBase
{
    private readonly SettingsBody _body;

    internal SettingsTab(SettingsBody body, SettingsPage page)
    {
        _body = body;
        Page = page;
        SelectCommand = new RelayCommand(() => _body.Page = Page);
    }

    public SettingsPage Page { get; }

    public string Label => Page.ToString();

    public bool IsSelected => _body.Page == Page;

    public IRelayCommand SelectCommand { get; }

    internal void Refresh() => Raise(nameof(IsSelected));
}

/// <summary>The view models the Settings pages are bound to: the same ones the rest of the window uses.</summary>
public sealed record SettingsSources(
    GeneralSettingsSources General,
    ChangeListOptionsViewModel Changes,
    DiffLayoutViewModel Layout,
    DiffWhitespaceViewModel Whitespace);

/// <summary>The General page's view models: the theme, the terminal, and what a switch blocked by local changes does.</summary>
public sealed record GeneralSettingsSources(ThemeViewModel Theme, TerminalChoiceViewModel Terminal, SwitchStashViewModel SwitchStash);

/// <summary>
/// The Settings dialog's body. Each control is bound to the same view model the rest of the window uses (the theme, the
/// Unified/Split switch), so a change applies and saves at once, and a change made elsewhere shows here.
/// </summary>
public sealed class SettingsBody : ViewModelBase
{
    private readonly Func<IdentityListViewModel>? _identities;
    private SettingsPage _page;
    private IdentityListViewModel? _identityList;

    /// <param name="identities">Makes the Identities page's list the first time the page is shown; null leaves it empty.</param>
    public SettingsBody(SettingsSources sources, SettingsPage page, Func<IdentityListViewModel>? identities = null)
    {
        _identities = identities;
        (Theme, Terminal, SwitchStash) = sources.General;
        Changes = sources.Changes;
        Layout = sources.Layout;
        Whitespace = sources.Whitespace;
        Tabs = Enum.GetValues<SettingsPage>().Select(each => new SettingsTab(this, each)).ToArray();
        _page = page;
        EnsureIdentities();
    }

    public IReadOnlyList<SettingsTab> Tabs { get; }

    /// <summary>The page shown.</summary>
    public SettingsPage Page
    {
        get => _page;
        set
        {
            if (SetField(ref _page, value))
            {
                Raise(nameof(IsGeneral));
                Raise(nameof(IsChanges));
                Raise(nameof(IsDiffs));
                Raise(nameof(IsIdentities));
                EnsureIdentities();
            }

            foreach (var tab in Tabs)
            {
                tab.Refresh();
            }
        }
    }

    public bool IsGeneral => _page == SettingsPage.General;

    public bool IsChanges => _page == SettingsPage.Changes;

    public bool IsDiffs => _page == SettingsPage.Diffs;

    public bool IsIdentities => _page == SettingsPage.Identities;

    /// <summary>Identities → the saved list and its editor; made the first time the page is shown.</summary>
    public IdentityListViewModel? Identities
    {
        get => _identityList;
        private set => SetField(ref _identityList, value);
    }

    /// <summary>General → Theme.</summary>
    public ThemeViewModel Theme { get; }

    /// <summary>General → Open in Terminal uses.</summary>
    public TerminalChoiceViewModel Terminal { get; }

    /// <summary>General → Branch switching: stash and re-apply without asking.</summary>
    public SwitchStashViewModel SwitchStash { get; }

    /// <summary>Changes → Show changes as (the same choice as the Changes pane's Group by folder).</summary>
    public ChangeListOptionsViewModel Changes { get; }

    /// <summary>Diffs → Layout.</summary>
    public DiffLayoutViewModel Layout { get; }

    /// <summary>Diffs → Ignore whitespace.</summary>
    public DiffWhitespaceViewModel Whitespace { get; }

    private void EnsureIdentities()
    {
        if (IsIdentities && _identityList is null && _identities is not null)
        {
            Identities = _identities();
        }
    }
}

/// <summary>
/// Settings (Ctrl+,, File → Settings…, the toolbar's Settings popup and the palette): the app's options in one dialog over
/// the shared overlay. Changes apply immediately; there is no OK button.
/// </summary>
public sealed class SettingsViewModel
{
    private readonly OverlayViewModel _overlay;
    private readonly SettingsSources _sources;

    public SettingsViewModel(OverlayViewModel overlay, SettingsSources sources)
    {
        _overlay = overlay;
        _sources = sources;
        OpenCommand = new RelayCommand(() => _ = OpenAsync(SettingsPage.General));
        OpenIdentitiesCommand = new RelayCommand(() => _ = OpenAsync(SettingsPage.Identities));
    }

    /// <summary>Opens Settings on its first page.</summary>
    public IRelayCommand OpenCommand { get; }

    /// <summary>Opens Settings on its Identities page.</summary>
    public IRelayCommand OpenIdentitiesCommand { get; }

    /// <summary>The Identities page's list; set by the shell, which owns the status bar that also uses it.</summary>
    public IdentitiesViewModel? Identities { get; set; }

    /// <summary>The open dialog's body, for tests; null while Settings is closed.</summary>
    public SettingsBody? Body { get; private set; }

    /// <summary>Opens Settings on <paramref name="page"/> and waits until it closes.</summary>
    public async Task OpenAsync(SettingsPage page)
    {
        _sources.General.Terminal.Refresh();
        var identities = Identities;
        var body = Body = new SettingsBody(_sources, page, identities is null ? null : identities.CreateList);
        var dialog = new DialogViewModel("Settings")
        {
            Subtitle = "Changes apply immediately and are kept for next time.",
            Body = body,
            Width = 640,
        };
        dialog.AddButton("Close", "close", DialogButtonKind.Primary);
        await _overlay.ShowAsync(dialog);
        if (ReferenceEquals(Body, body))
        {
            Body = null;
            identities?.ReleaseList();
        }
    }
}
