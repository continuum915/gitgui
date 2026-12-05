using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Infrastructure.Platform;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Settings → General → Open in Terminal uses: the saved choice, its availability, and how each terminal starts.</summary>
public sealed class TerminalChoiceTests
{
    private const string Folder = @"C:\repos\a";

    private readonly Ui _ui = new();

    private TerminalChoiceViewModel Terminal => _ui.Bar.Folder.Terminal;

    private static string? Everything(string program) => program switch
    {
        "wt.exe" => @"C:\bin\wt.exe",
        "pwsh.exe" => @"C:\bin\pwsh.exe",
        "git-bash.exe" => @"C:\Program Files\Git\git-bash.exe",
        _ => null
    };

    private static string? Nothing(string program) => null;

    [Fact]
    public async Task Open_in_terminal_starts_the_chosen_terminal()
    {
        await _ui.H.OpenAAsync();
        Terminal.Apply(TerminalChoice.GitBash);

        await _ui.Bar.Folder.OpenInTerminalCommand.ExecuteAsync(null);

        Assert.Equal([TerminalChoice.GitBash], _ui.H.Terminal.Choices);
        Assert.Equal([Harness.RepoA], _ui.H.Terminal.Opened);
    }

    [Fact]
    public async Task A_chosen_terminal_that_is_gone_falls_back_and_says_so()
    {
        await _ui.H.OpenAAsync();
        Terminal.Apply(TerminalChoice.PowerShell7);
        _ui.H.Terminal.Missing[TerminalChoice.PowerShell7] = "pwsh.exe wasn't found";

        await _ui.Bar.Folder.OpenInTerminalCommand.ExecuteAsync(null);

        Assert.Equal([TerminalChoice.AutoDetect], _ui.H.Terminal.Choices);
        Assert.Equal(MessageSeverity.Warning, _ui.State.Severity);
        Assert.Contains("PowerShell 7 couldn't be used (pwsh.exe wasn't found)", _ui.State.Warning);
    }

    [Fact]
    public async Task Choosing_a_terminal_saves_it()
    {
        Terminal.Selected = Terminal.Options.Single(option => option.Choice == TerminalChoice.CommandPrompt);

        Assert.Equal(TerminalChoice.CommandPrompt, Terminal.Choice);
        await Ui.UntilAsync(() => _ui.H.Git.SavedStates.Count > 0);
        Assert.Equal(TerminalChoice.CommandPrompt, _ui.H.Git.SavedStates[^1].Settings!.Terminal);
    }

    [Fact]
    public void A_terminal_that_is_not_installed_is_greyed_out_with_the_reason_and_cannot_be_chosen()
    {
        _ui.H.Terminal.Missing[TerminalChoice.WindowsTerminal] = "wt.exe wasn't found";
        Terminal.Refresh();

        var option = Terminal.Options.Single(each => each.Choice == TerminalChoice.WindowsTerminal);
        Assert.False(option.IsAvailable);
        Assert.Equal("Not available: wt.exe wasn't found.", option.Reason);

        Terminal.Selected = option;

        Assert.Equal(TerminalChoice.AutoDetect, Terminal.Choice);
        Assert.Empty(_ui.H.Git.SavedStates);
    }

    [Fact]
    public void The_options_are_every_terminal_with_auto_detect_first_and_selected_by_default()
    {
        Assert.Equal(
            ["Auto-detect", "Windows Terminal", "PowerShell 7", "Windows PowerShell", "Git Bash", "Command Prompt"],
            Terminal.Options.Select(option => option.Label));
        Assert.Equal(TerminalChoice.AutoDetect, Terminal.Selected?.Choice);
    }

    [Fact]
    public void Applying_the_saved_choice_does_not_save_it_again()
    {
        Terminal.Apply(TerminalChoice.WindowsPowerShell);

        Assert.Equal(TerminalChoice.WindowsPowerShell, Terminal.Selected?.Choice);
        Assert.Empty(_ui.H.Git.SavedStates);
    }

    [Fact]
    public async Task Settings_checks_availability_again_when_it_opens()
    {
        await _ui.Theme.LoadAsync();
        _ui.H.Terminal.Missing[TerminalChoice.GitBash] = "git-bash.exe wasn't found";

        _ui.Shell.Settings.OpenCommand.Execute(null);
        await Ui.UntilAsync(() => _ui.Shell.Settings.Body is not null);

        Assert.False(_ui.Shell.Settings.Body!.Terminal.Options.Single(option => option.Choice == TerminalChoice.GitBash).IsAvailable);
    }

    [Theory]
    [InlineData(TerminalChoice.WindowsTerminal, @"C:\bin\wt.exe", new[] { "-d", Folder })]
    [InlineData(TerminalChoice.PowerShell7, @"C:\bin\pwsh.exe", new[] { "-NoLogo" })]
    [InlineData(TerminalChoice.GitBash, @"C:\Program Files\Git\git-bash.exe", new[] { $"--cd={Folder}" })]
    public void Each_installed_terminal_starts_in_the_folder(TerminalChoice choice, string program, string[] arguments)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var (start, note) = SystemTerminalLauncher.Plan(Folder, choice, Everything);

        Assert.Null(note);
        Assert.Equal(program, start.FileName);
        Assert.Equal(arguments, start.ArgumentList);
        Assert.Equal(Folder, start.WorkingDirectory);
        Assert.False(start.UseShellExecute);
    }

    [Theory]
    [InlineData(TerminalChoice.WindowsPowerShell, @"WindowsPowerShell\v1.0\powershell.exe")]
    [InlineData(TerminalChoice.CommandPrompt, @"\cmd.exe")]
    public void Windows_own_shells_are_always_available_and_found_by_full_path(TerminalChoice choice, string ending)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Null(SystemTerminalLauncher.Unavailable(choice, Nothing));
        var (start, note) = SystemTerminalLauncher.Plan(Folder, choice, Nothing);

        Assert.Null(note);
        Assert.EndsWith(ending, start.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Folder, start.WorkingDirectory);
    }

    [Fact]
    public void A_missing_choice_falls_back_to_the_detected_terminal_with_a_note()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal("git-bash.exe wasn't found", SystemTerminalLauncher.Unavailable(TerminalChoice.GitBash, Nothing));
        var (start, note) = SystemTerminalLauncher.Plan(Folder, TerminalChoice.GitBash, p => p == "pwsh.exe" ? @"C:\bin\pwsh.exe" : null);

        Assert.Equal(@"C:\bin\pwsh.exe", start.FileName);
        Assert.StartsWith("Git Bash couldn't be used (git-bash.exe wasn't found), so the detected terminal opened instead.", note);
    }

    [Fact]
    public void Windows_terminal_with_a_semicolon_in_the_folder_falls_back_with_a_note()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var (start, note) = SystemTerminalLauncher.Plan(@"C:\repos\a;b", TerminalChoice.WindowsTerminal, Everything);

        Assert.Equal(@"C:\bin\pwsh.exe", start.FileName);
        Assert.Contains("can't open a folder whose path contains ';'", note);
    }

    [Fact]
    public void Auto_detect_needs_no_note()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var (start, note) = SystemTerminalLauncher.Plan(Folder, TerminalChoice.AutoDetect, Everything);

        Assert.Null(note);
        Assert.Equal(@"C:\bin\wt.exe", start.FileName);
    }
}
