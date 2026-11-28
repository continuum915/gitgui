using System.ComponentModel;
using GitGui.App.ViewModels;
using GitGui.Infrastructure.Platform;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Open in Terminal: the repository bar's command, its palette row and which terminal is started.</summary>
public sealed class OpenInTerminalTests
{
    private readonly Ui _ui = new();

    [Fact]
    public void Is_off_until_a_repository_is_open()
    {
        Assert.False(_ui.Bar.Folder.OpenInTerminalCommand.CanExecute(null));

        _ui.Bar.Folder.OpenInTerminalCommand.Execute(null);

        Assert.Empty(_ui.H.Terminal.Opened);
    }

    [Fact]
    public async Task Opens_in_the_repository_root()
    {
        await _ui.H.OpenAAsync();

        Assert.True(_ui.Bar.Folder.OpenInTerminalCommand.CanExecute(null));
        await _ui.Bar.Folder.OpenInTerminalCommand.ExecuteAsync(null);

        Assert.Equal([Harness.RepoA], _ui.H.Terminal.Opened);
        Assert.Empty(_ui.H.Explorer.Opened);
    }

    [Fact]
    public async Task A_terminal_that_will_not_start_is_reported_as_an_error_not_a_crash()
    {
        await _ui.H.OpenAAsync();
        _ui.H.Terminal.Failure = new Win32Exception("The system cannot find the file specified.");

        await _ui.Bar.Folder.OpenInTerminalCommand.ExecuteAsync(null);

        Assert.Equal("Could not open a terminal: The system cannot find the file specified.", _ui.State.Message);
        Assert.Equal(MessageSeverity.Error, _ui.State.Severity);
    }

    [Fact]
    public async Task The_palette_lists_it_and_runs_it()
    {
        var palette = _ui.Palette;
        palette.IsOpen = true;
        palette.Filter = "terminal";
        var row = Assert.Single(palette.Rows, r => r.Label == "Open in Terminal");
        Assert.Equal("Open a repository first", row.Item.Reason?.Invoke());
        Assert.Equal("Ctrl Shift T", row.Item.Shortcut);

        await _ui.H.OpenAAsync();
        palette.IsOpen = true;
        palette.Filter = "powershell";
        palette.RunHighlightedCommand.Execute(null);

        Assert.Equal([Harness.RepoA], _ui.H.Terminal.Opened);
    }

    [Fact]
    public void Windows_Terminal_is_preferred_and_gets_the_folder_as_one_argument()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var start = SystemTerminalLauncher.StartInfo(@"C:\my repos\a", p => p == "wt.exe" ? @"C:\bin\wt.exe" : @"C:\bin\pwsh.exe");

        Assert.Equal(@"C:\bin\wt.exe", start.FileName);
        Assert.Equal(["-d", @"C:\my repos\a"], start.ArgumentList);
        Assert.Equal(@"C:\my repos\a", start.WorkingDirectory);
        Assert.False(start.UseShellExecute);
    }

    [Fact]
    public void Without_Windows_Terminal_PowerShell_7_opens_in_the_folder()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var start = SystemTerminalLauncher.StartInfo(@"C:\repos\a", p => p == "pwsh.exe" ? @"C:\bin\pwsh.exe" : null);

        Assert.Equal(@"C:\bin\pwsh.exe", start.FileName);
        Assert.Equal(@"C:\repos\a", start.WorkingDirectory);
    }

    [Fact]
    public void A_folder_with_a_semicolon_skips_Windows_Terminal_and_Windows_PowerShell_is_the_last_resort()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var start = SystemTerminalLauncher.StartInfo(@"C:\repos\a;b", p => p == "wt.exe" ? @"C:\bin\wt.exe" : null);

        Assert.EndsWith(@"WindowsPowerShell\v1.0\powershell.exe", start.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(@"C:\repos\a;b", start.WorkingDirectory);
    }
}
