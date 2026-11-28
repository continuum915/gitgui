using GitGui.App.ViewModels;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Open in Explorer: the repository bar's command, its palette row and its shortcut.</summary>
public sealed class OpenInExplorerTests
{
    private readonly Ui _ui = new();

    [Fact]
    public void Is_off_until_a_repository_is_open()
    {
        Assert.False(_ui.Bar.Folder.OpenInExplorerCommand.CanExecute(null));

        _ui.Bar.Folder.OpenInExplorerCommand.Execute(null);

        Assert.Empty(_ui.H.Explorer.Opened);
    }

    [Fact]
    public async Task Opens_the_repository_root()
    {
        await _ui.H.OpenAAsync();

        Assert.True(_ui.Bar.Folder.OpenInExplorerCommand.CanExecute(null));
        await _ui.Bar.Folder.OpenInExplorerCommand.ExecuteAsync(null);

        Assert.Equal([Harness.RepoA], _ui.H.Explorer.Opened);
    }

    [Fact]
    public async Task A_missing_folder_is_reported_as_an_error_not_a_crash()
    {
        await _ui.H.OpenAAsync();
        _ui.H.Explorer.Failure = new DirectoryNotFoundException(@"The folder C:\repos\a does not exist.");

        await _ui.Bar.Folder.OpenInExplorerCommand.ExecuteAsync(null);

        Assert.Equal(@"Could not open the folder: The folder C:\repos\a does not exist.", _ui.State.Message);
        Assert.Equal(MessageSeverity.Error, _ui.State.Severity);
    }

    [Fact]
    public async Task The_palette_lists_it_and_runs_it()
    {
        var palette = _ui.Palette;
        palette.IsOpen = true;
        palette.Filter = "explorer";
        var row = Assert.Single(palette.Rows, r => r.Label == "Open in Explorer");
        Assert.Equal("Open a repository first", row.Item.Reason?.Invoke());
        Assert.Equal("Ctrl Shift E", row.Item.Shortcut);

        await _ui.H.OpenAAsync();
        palette.IsOpen = true;
        palette.Filter = "reveal";
        palette.RunHighlightedCommand.Execute(null);

        Assert.Equal([Harness.RepoA], _ui.H.Explorer.Opened);
    }
}
