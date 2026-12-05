namespace GitGui.Domain.App;

/// <summary>Which terminal Open in Terminal starts. Auto-detect tries Windows Terminal, then PowerShell 7, then Windows PowerShell.</summary>
public enum TerminalChoice
{
    AutoDetect,
    WindowsTerminal,
    PowerShell7,
    WindowsPowerShell,
    GitBash,
    CommandPrompt
}

public static class TerminalChoices
{
    /// <summary>The name the Settings dialog and messages use ("Windows Terminal", "Git Bash").</summary>
    public static string Label(this TerminalChoice choice) => choice switch
    {
        TerminalChoice.WindowsTerminal => "Windows Terminal",
        TerminalChoice.PowerShell7 => "PowerShell 7",
        TerminalChoice.WindowsPowerShell => "Windows PowerShell",
        TerminalChoice.GitBash => "Git Bash",
        TerminalChoice.CommandPrompt => "Command Prompt",
        _ => "Auto-detect"
    };
}
