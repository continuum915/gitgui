using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The repository menu shows the open clone's worktrees and folds recents by clone.</summary>
public sealed class RepositoryMenuGroupTests
{
    private const string Main = @"C:\src\ledger";
    private const string Limits = @"C:\src\ledger.limits";
    private const string Web = @"C:\src\web";
    private const string WebDocs = @"C:\src\web.docs";
    private const string Tools = @"C:\src\tools";

    private readonly Ui _ui = new();

    private async Task StartAsync()
    {
        _ui.H.Worktrees.Arrange(Main, "main", FakeWorktrees.Make(Limits, "feature/limits"));
        _ui.H.Worktrees.OtherClones.Add([FakeWorktrees.Make(Web, "main", main: true), FakeWorktrees.Make(WebDocs, "docs")]);
        foreach (var path in new[] { Main, Limits, Web, WebDocs, Tools })
        {
            _ui.H.Git.AddRepository(path, Harness.Status());
        }

        _ui.H.Git.State = new AppState(Main, [Main, WebDocs, Limits, Web, Tools]);
        await _ui.Bar.StartCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Worktrees.Rows.Count == 2);
    }

    [Fact]
    public async Task Recents_leave_out_the_open_clone_and_show_each_other_clone_once()
    {
        await StartAsync();

        // limits is a worktree of the open clone (listed in the group); web and web.docs are one clone, its most recent entry wins.
        await Ui.UntilAsync(() => _ui.Picker.Lists.Recents.Count == 2);
        Assert.Equal([WebDocs, Tools], _ui.Picker.Lists.Recents.Select(row => row.Path));
        Assert.Equal("Add worktree to ledger…", _ui.Picker.AddWorktreeLabel);
    }

    [Fact]
    public async Task A_worktree_in_the_menu_opens_and_closes_the_menu()
    {
        await StartAsync();
        _ui.Picker.IsOpen = true;

        _ui.Picker.OpenWorktreeCommand.Execute(_ui.Worktrees.Rows.Single(row => row.Path == Limits));

        Assert.False(_ui.Picker.IsOpen);
        await Ui.UntilAsync(() => _ui.Bar.ActiveRoot == Limits);
    }

    [Fact]
    public async Task The_palette_offers_to_open_each_other_worktree()
    {
        await StartAsync();

        var open = PaletteSources.Worktrees(_ui.Worktrees, _ui.Compare.Sides).Where(item => item.Label.StartsWith("Open ", StringComparison.Ordinal)).ToArray();

        var item = Assert.Single(open);
        Assert.Equal("Open worktree: limits", item.Label);
        Assert.Equal("feature/limits", item.Detail);
    }
}
