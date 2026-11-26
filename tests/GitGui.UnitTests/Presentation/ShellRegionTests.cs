using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The shell's regions: what each one hosts, and the small UI state they own.</summary>
public sealed class ShellRegionTests
{
    private readonly Ui _ui = new();

    [Fact]
    public void The_shell_composes_the_regions_and_the_regions_share_one_set_of_feature_view_models()
    {
        Assert.Same(_ui.Toolbar, _ui.Shell.Toolbar);
        Assert.Same(_ui.Sidebar, _ui.Shell.Sidebar);
        Assert.Same(_ui.Workspace, _ui.Shell.Workspace);
        Assert.Same(_ui.Overlay, _ui.Shell.Overlay);
        Assert.Same(_ui.State, _ui.Shell.Status);
        Assert.Same(_ui.Toolbar.Repository, _ui.Sidebar.Repository);
        Assert.Same(_ui.Toolbar.Branches, _ui.Sidebar.Branches);
        Assert.Same(_ui.SidebarLists, _ui.Sidebar.Lists);
        Assert.Same(_ui.Workspace, _ui.Sidebar.Workspace);
    }

    [Fact]
    public void The_sidebar_toggles_and_starts_visible()
    {
        Assert.True(_ui.Sidebar.IsVisible);

        _ui.Sidebar.ToggleCommand.Execute(null);
        Assert.False(_ui.Sidebar.IsVisible);

        _ui.Sidebar.ToggleCommand.Execute(null);
        Assert.True(_ui.Sidebar.IsVisible);
    }

    [Fact]
    public async Task Disposing_the_shell_disposes_the_toolbar_and_workspace_children()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        var raised = 0;
        _ui.Remote.PropertyChanged += (_, _) => raised++;
        _ui.Theme.PropertyChanged += (_, _) => raised++;
        _ui.Workspace.PropertyChanged += (_, _) => raised++;
        _ui.History.PropertyChanged += (_, _) => raised++;

        _ui.Shell.Dispose();
        _ui.Theme.Preference = GitGui.Domain.App.ThemePreference.Dark;
        _ui.History.IsActive = true;

        Assert.Equal(0, raised);
    }
}
